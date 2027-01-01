using System.Net;
using System.Drawing;
using System.Security.Cryptography.X509Certificates;

class MainWindow : Form
{
    readonly ComboBox mainPort = Picker();
    readonly Button save = new() { Text = "Save setup", Height = 34 };
    record Setup(bool IsAlt, string Model, uint? Main, uint? Alt);
    static string Config => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "1M1K", "setup.json");
    Setup? setup;
    readonly ComboBox role = Picker(), lan = Picker(), monitor = Picker(), source = Picker();
    readonly TextBox peer = new(), pin = new(), mine = new() { ReadOnly = true };
    readonly Button start = new() { Text = "Connect" }, stop = new() { Text = "Stop" }, scan = new() { Text = "Scan displays" };
    readonly Label status = new() { AutoSize = false, Height = 84, ForeColor = Color.Aquamarine };
    readonly X509Certificate2 identity = Link.Identity();
    readonly Input router = new();
    readonly FlowLayoutPanel fields = new() { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    CancellationTokenSource? session;
    Link? connection;
    bool controlling, active, busy, closing, receiver, registered;
    MonitorProbe.ScreenInfo? screen;
    uint dest;
    Point saved;
    static ComboBox Picker() => new() { DropDownStyle = ComboBoxStyle.DropDownList };
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--check")) { Checks.Run().GetAwaiter().GetResult(); return; }
        ApplicationConfiguration.Initialize();
        if (args.Contains("--check-display"))
        {
            using var view = new MainWindow();
            var screens = MonitorProbe.Scan();
            if (screens.Count == 0) throw new IOException("No displays");
            view.monitor.Items.AddRange(screens.ToArray());
            foreach (var m in screens)
            {
                view.monitor.SelectedItem = m;
                if (view.mainPort.Items.Count != m.Sources.Length || view.source.Items.Count != m.Sources.Length) throw new IOException("Source list mismatch");
                Console.WriteLine(m);
            }
            if (view.setup != null)
            {
                view.monitor.SelectedItem = screens.Single(x => x.Model == view.setup.Model);
                if (view.receiver != view.setup.IsAlt || (view.source.SelectedItem as Port)?.Id != view.setup.Alt) throw new IOException("Role restore failed");
            }
            return;
        }
        Application.Run(new MainWindow());
    }
    public MainWindow()
    {
        Text = "1M1K   /   One Mouse, One Keyboard";
        ClientSize = new Size(540, 855); MinimumSize = new Size(540, 520);
        BackColor = Color.FromArgb(19, 23, 30); ForeColor = Color.WhiteSmoke; Font = new Font("Segoe UI", 10);
        Padding = new Padding(20); Controls.Add(fields);
        void Add(Control c, int width = 460) { c.Width = width; fields.Controls.Add(c); }
        void Field(string label, Control c) { Add(new Label { Text = label, Height = 22, ForeColor = Color.LightSteelBlue }); Add(c); }
        Add(new Label { Text = "1M1K    /    Local switch", Font = new Font("Segoe UI", 18, FontStyle.Bold), Height = 44 });
        Field("This PC  ·  choose its role", role); role.Items.AddRange(["Main PC  ·  share this mouse and keyboard", "Alt PC  ·  receive input from Main PC"]);
        Field("Shared monitor  ·  check which PC is visible", monitor);
        Field("Main PC input", mainPort);
        Field("Alt PC input", source);
        var mark = new Button { Text = "Assign active input to this PC", Height = 36, FlatStyle = FlatStyle.Flat };
        mark.Click += (_, _) =>
        {
            if (session != null || busy || role.SelectedIndex < 0 || monitor.SelectedItem is not MonitorProbe.ScreenInfo m) return;
            var other = receiver ? mainPort : source;
            if (other.SelectedItem is Port port && port.Id == m.Current) other.SelectedIndex = -1;
            (receiver ? source : mainPort).SelectedItem = new Port(m.Current);
            status.Text = "Check both ports and save this setup.";
        };
        Add(mark); save.FlatStyle = FlatStyle.Flat; Add(save);
        try { if (File.Exists(Config)) setup = System.Text.Json.JsonSerializer.Deserialize<Setup>(File.ReadAllText(Config)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        save.Click += (_, _) => SaveSetup();
        Field("Local network address", lan); lan.Items.AddRange(Lan.List()); if (lan.Items.Count > 0) lan.SelectedIndex = 0;
        mine.Text = Link.Pin(identity);
        Field("This PC’s session fingerprint  ·  copy to the other PC", mine);
        Field("Other PC’s local IPv4 address", peer);
        Field("Other PC’s fingerprint  ·  verify directly on its screen", pin);
        var actions = new FlowLayoutPanel { Height = 52, WrapContents = false }; Add(actions, 480);
        foreach (var b in new[] { scan, start, stop })
        {
            b.Size = new Size(146, 42); b.FlatStyle = FlatStyle.Flat; b.ForeColor = Color.White; b.BackColor = Color.FromArgb(42, 55, 71); actions.Controls.Add(b);
        }
        start.BackColor = Color.FromArgb(18, 105, 85); stop.Enabled = false; Add(status);
        monitor.SelectedIndexChanged += (_, _) => Populate();
        role.SelectedIndexChanged += (_, _) => { receiver = role.SelectedIndex == 1; Populate(); Ready(); };
        if (setup != null) role.SelectedIndex = setup.IsAlt ? 1 : 0;
        scan.Click += async (_, _) => await Scan();
        Shown += async (_, _) => await Scan();
        start.Click += async (_, _) => { if (connection == null) await Connect(); else await Switch(); };
        stop.Click += (_, _) => End();
        Deactivate += (_, _) => { if (controlling) End(); };
        FormClosing += (_, e) => { if (session != null || busy) { closing = true; e.Cancel = true; End(); } };
        FormClosed += (_, _) => identity.Dispose();
    }
    record Port(uint Id) { public override string ToString() => MonitorProbe.Label(Id); }
    void Populate()
    {
        mainPort.Items.Clear(); source.Items.Clear();
        if (monitor.SelectedItem is not MonitorProbe.ScreenInfo m) return;
        foreach (var id in m.Sources) { mainPort.Items.Add(new Port(id)); source.Items.Add(new Port(id)); }
        if (setup?.Model == m.Model)
        {
            if (setup.Main is uint a) mainPort.SelectedItem = new Port(a);
            if (setup.Alt is uint b) source.SelectedItem = new Port(b);
        }
        else if (role.SelectedIndex >= 0)
        {
            (receiver ? source : mainPort).SelectedItem = new Port(m.Current);
        }
        status.Text = "DDC sees the active port only. Check the cable labels before saving. No input will change during setup.";
    }
    bool SaveSetup()
    {
        var a = (mainPort.SelectedItem as Port)?.Id;
        var b = (source.SelectedItem as Port)?.Id;
        if (role.SelectedIndex < 0) { status.Text = "Choose Main PC or Alt PC."; return false; }
        if (monitor.SelectedItem is not MonitorProbe.ScreenInfo m || monitor.Items.Cast<MonitorProbe.ScreenInfo>().Count(x => x.Model == m.Model) != 1)
        {
            status.Text = "Select a uniquely identifiable shared monitor."; return false;
        }
        if (a == b || b == null || (!receiver && a == null)) { status.Text = "Choose different ports for Main and Alt. On Alt you can leave Main blank."; return false; }
        if (!receiver && a != m.Current) { status.Text = "Display the Main PC on this monitor and rescan before connecting."; return false; }
        try
        {
            var next = new Setup(receiver, m.Model, a, b);
            Directory.CreateDirectory(Path.GetDirectoryName(Config)!);
            File.WriteAllText(Config + ".tmp", System.Text.Json.JsonSerializer.Serialize(next));
            File.Move(Config + ".tmp", Config, true);
            setup = next;
            status.Text = "Saved on this PC. " + m.Model + "   /   Main: " + (mainPort.SelectedItem?.ToString() ?? "unset") + "   /   Alt: " + source.SelectedItem;
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { status.Text = "Could not save setup."; return false; }
    }
    void Ready()
    {
        bool idle = session == null && !busy;
        role.Enabled = peer.Enabled = pin.Enabled = lan.Enabled = idle;
        monitor.Enabled = mainPort.Enabled = source.Enabled = scan.Enabled = save.Enabled = idle;
        stop.Enabled = session != null; start.Enabled = idle || (!receiver && connection != null && !busy && !active);
        start.Text = receiver ? "Allow once" : connection != null ? "Switch · Alt+X" : "Connect";
        if (idle) status.Text = role.SelectedIndex < 0 ? "Choose Main PC or Alt PC, then your monitor. Verify which cable goes to each PC." : receiver ? "Only allow a trusted PC. It can type and click on this desktop. Alt+X stops access." : "Check Main and Alt inputs. Click Allow once on Alt first. Alt+X switches after connection.";
    }
    async Task Scan()
    {
        busy = true; Ready(); monitor.Items.Clear(); source.Items.Clear(); status.Text = "Reading DDC inputs…";
        string? error = null;
        try
        {
            var screens = await Task.Run(() => MonitorProbe.Scan()); monitor.Items.AddRange(screens.ToArray());
            var matches = screens.Where(m => m.Model == setup?.Model).ToList();
            if (matches.Count == 1) monitor.SelectedItem = matches[0];
            else if (screens.Count == 1 && setup == null) monitor.SelectedIndex = 0; if (screens.Count == 0) error = "No supported display. Check DDC/CI.";
        }
        catch (Exception e) { error = e.Message; }
        busy = false; Ready(); if (error != null) status.Text = error; if (closing) Close();
    }
    void End()
    {
        if (controlling) { controlling = false; Input.Capture(Handle, false); Cursor.Clip = Rectangle.Empty; Cursor.Show(); Cursor.Position = saved; }
        router.Release(); session?.Cancel(); connection?.Dispose();
    }
    async Task Connect()
    {
        if (!SaveSetup()) return;
        if (lan.SelectedItem is not Lan local || !IPAddress.TryParse(peer.Text.Trim(), out var ip) || !local.Allows(ip)) { status.Text = "Choose a local address and enter a peer on the same private subnet."; return; }
        var key = pin.Text.Trim().ToUpperInvariant();
        if (key.Length != 32 || !key.All(Uri.IsHexDigit) || key == mine.Text) { status.Text = "Enter the other PC’s 32-character fingerprint."; return; }
        screen = monitor.SelectedItem as MonitorProbe.ScreenInfo;
        if (!receiver && (screen == null || source.SelectedItem is not Port)) { status.Text = "Choose the shared monitor and alternate input."; return; }
        dest = ((Port)source.SelectedItem!).Id;
        registered = Input.RegisterHotKey(Handle, 1, 0x4001, 0x58);
        if (!registered) { status.Text = "Alt+X is in use. Free it before connecting."; return; }
        session = new(); Ready(); string result = "Session ended.";
        try
        {
            session.CancelAfter(90000);
            status.Text = receiver ? "Waiting for the specified controller for 90 seconds…" : "Authenticating paired PC…";
            connection = await Link.Open(receiver, local, ip, key, identity, session.Token);
            session.Token.ThrowIfCancellationRequested(); session.CancelAfter(Timeout.Infinite);
            Ready(); status.Text = receiver ? "Paired. Waiting for switch. Alt+X disconnects." : "Paired. Alt+X switches control. Alt+X or Escape returns.";
            await connection.Pump(msg =>
            {
                if (!receiver) throw new IOException("Unexpected receiver data.");
                if (msg[0] == 5) { active = true; status.Text = "REMOTE CONTROL ACTIVE   /   Alt+X stops access."; return; }
                if (!active) throw new IOException("Input outside session.");
                router.Apply(msg);
            }, session.Token);
        }
        catch (Exception e) { if (!session.IsCancellationRequested) result = "Connection ended. " + e.Message; }
        finally
        {
            End(); while (busy) await Task.Delay(50);
            if (active && !receiver && screen != null)
            {
                status.Text = "Restoring monitor input…";
                try { await Task.Run(() => MonitorProbe.Scan(screen.Model, dest, screen.Current)); }
                catch { result = "Could not restore via DDC. Use the monitor input button to select " + MonitorProbe.Label(screen.Current); }
            }
            active = false; connection = null; session.Dispose(); session = null;
            Input.UnregisterHotKey(Handle, 1); registered = false; Ready(); status.Text = result; if (closing) Close();
        }
    }
    async Task Switch()
    {
        if (receiver || busy || connection == null || screen == null || session == null || session.IsCancellationRequested) return;
        busy = true; Ready(); status.Text = "Switching monitor…";
        try
        {
            await Task.Run(() => MonitorProbe.Scan(screen.Model, screen.Current, dest));
            active = true;
            if (session.IsCancellationRequested) return;
            Activate(); if (Form.ActiveForm != this || !Input.Capture(Handle, true)) throw new IOException("Cannot capture input.");
            controlling = true; saved = Cursor.Position;
            Cursor.Clip = new Rectangle(PointToScreen(new Point(8, 8)), new Size(1, 1)); Cursor.Hide();
            connection.Send(Input.Packet(5, 0, 0)); status.Text = "SHARING INPUT   /   Alt+X or Escape returns. Losing focus stops sharing.";
        }
        catch (Exception e) { status.Text = e.Message; End(); }
        finally { busy = false; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && registered) { if (receiver || active || busy) End(); else _ = Switch(); }
        if (m.Msg == 0xff && controlling && m.WParam == IntPtr.Zero) router.Read(m.LParam, connection!.Send, End);
        base.WndProc(ref m);
    }
}
