using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Drawing;
using System.Security.Cryptography.X509Certificates;

class MainWindow : Form
{
    readonly ComboBox mainPort = Picker();
    readonly Button save = new() { Text = "Save setup", Height = 34 };
    record Setup(bool IsAlt, string Model, uint? Main, uint? Alt, string? Name = null);
    static string Config => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "1M1K", "setup.json");
    Setup? setup;
    readonly ComboBox role = Picker(), nearby = Picker(), monitor = Picker(), source = Picker();
    readonly TextBox nickname = new() { MaxLength = 24 };
    readonly Button edit = new(), forget = new(), find = new();
    readonly CheckBox startup = new() { Text = "Open 1M1K at sign-in", Height = 32 };
    readonly Label digits = new() { TextAlign = ContentAlignment.MiddleCenter, BackColor = Slate, ForeColor = Mint, Font = new Font("Segoe UI", 23, FontStyle.Bold) };
    readonly Label headline = new(), summary = new(), intro = new();
    readonly FlowLayoutPanel configPage = Stack(), pairPage = Stack();
    static FlowLayoutPanel Stack() => new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
    record Peer(string Name, string Id);
    Peer? trusted;
    static string TrustFile => Path.Combine(Pairing.Folder, "pair.json");
    bool editing = true, paused;
    TaskCompletionSource<bool>? request;
    static readonly Color Mint = Color.FromArgb(102, 235, 192), Night = Color.FromArgb(16, 19, 25), Slate = Color.FromArgb(39, 45, 56);

    readonly Button start = new() { Text = "Connect" }, stop = new() { Text = "Stop" }, scan = new() { Text = "Scan displays" };
    readonly Label status = new() { AutoSize = false, Height = 84, ForeColor = Color.Aquamarine };
    readonly X509Certificate2 identity = Pairing.LocalIdentity();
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
        using var mutex = new Mutex(true, @"Local\OneMouseOneKeyboard.UI", out bool first);
        if (!first) { MessageBox.Show("1M1K is already running. Open its existing window.", "1M1K"); return; }
        Application.Run(new MainWindow());
    }
    public MainWindow()
    {
        Text = "1M1K   /   0.2 Preview";
        ClientSize = new Size(506, 690); MinimumSize = new Size(490, 425);
        BackColor = Night; ForeColor = Color.WhiteSmoke; Font = new Font("Segoe UI", 10);
        Padding = new Padding(25, 19, 20, 12); Controls.Add(fields);
        void Row(Control parent, Control item, int height, int width = 432)
        {
            item.Size = new Size(width, height); item.Margin = new Padding(2, 3, 2, 4); parent.Controls.Add(item);
        }
        void Caption(Control panel, string text, Control control)
        {
            Row(panel, new Label { Text = text, ForeColor = Color.LightSteelBlue, TextAlign = ContentAlignment.BottomLeft }, 24);
            control.BackColor = Slate; control.ForeColor = Color.White;
            if (control is ComboBox combo) combo.FlatStyle = FlatStyle.Flat;
            control.Font = new Font("Segoe UI", 11); Row(panel, control, 34);
        }
        void Style(Button b, string title, bool primary = false)
        {
            b.Text = title; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
            b.BackColor = primary ? Mint : Slate; b.ForeColor = primary ? Night : Color.WhiteSmoke; b.Font = new Font("Segoe UI", 10, FontStyle.Bold);
        }
        Row(fields, new Label { Text = "1M1K     /     LOCAL SWITCH", ForeColor = Mint, Font = new Font("Segoe UI", 9, FontStyle.Bold) }, 21);
        headline.Font = new Font("Segoe UI", 20, FontStyle.Bold); Row(fields, headline, 45);
        summary.ForeColor = Color.LightSteelBlue; Row(fields, summary, 46);
        fields.Controls.Add(configPage);
        Caption(configPage, "Device name", nickname);
        Caption(configPage, "This PC", role);
        role.Items.AddRange(["Main PC  ·  share my keyboard and mouse", "Alt PC  ·  receive input"]);
        Caption(configPage, "Shared display  /  active input", monitor);
        Caption(configPage, "Main PC cable", mainPort); Caption(configPage, "Alt PC cable", source);
        Row(configPage, startup, 29);
        var configActions = new FlowLayoutPanel { Margin = Padding.Empty }; Row(configPage, configActions, 52, 446);
        Style(scan, "Rescan"); Style(save, "Save & continue", true);
        Row(configActions, scan, 42, 124); Row(configActions, save, 42, 300);
        fields.Controls.Add(pairPage);
        intro.Font = new Font("Segoe UI", 12, FontStyle.Bold); Row(pairPage, intro, 36); Row(pairPage, digits, 58);
        nearby.Font = new Font("Segoe UI", 12); nearby.FlatStyle = FlatStyle.Flat; nearby.BackColor = Slate; nearby.ForeColor = Color.White;
        Row(pairPage, nearby, 38);
        Style(find, "Refresh nearby PCs"); Row(pairPage, find, 36);
        Style(start, "Connect", true); Row(pairPage, start, 52);
        Style(stop, "Cancel"); Row(pairPage, stop, 40);
        Style(edit, "Edit setup"); Row(pairPage, edit, 38);
        Style(forget, "Forget device"); forget.ForeColor = Color.LightSalmon; Row(pairPage, forget, 38);
        Row(fields, status, 92);
        try
        {
            if (File.Exists(Config)) setup = JsonSerializer.Deserialize<Setup>(File.ReadAllText(Config));
            if (File.Exists(TrustFile)) trusted = JsonSerializer.Deserialize<Peer>(File.ReadAllText(TrustFile));
        }
        catch (Exception) { trusted = null; setup = null; }
        nickname.Text = setup?.Name ?? (setup?.IsAlt == true ? "Alt PC" : "");
        using (var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            startup.Checked = run?.GetValue("1M1K") != null;
        monitor.SelectedIndexChanged += (_, _) => Populate();
        role.SelectedIndexChanged += (_, _) => { receiver = role.SelectedIndex == 1; Populate(); Ready(); };
        if (setup != null) role.SelectedIndex = setup.IsAlt ? 1 : 0;
        scan.Click += async (_, _) => await Scan();
        save.Click += async (_, _) =>
        {
            if (!Pairing.ValidName(nickname.Text.Trim())) { status.Text = "Choose a name using letters, numbers, spaces, dots or dashes."; return; }
            if (!SaveSetup()) return;
            try
            {
                using var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                if (startup.Checked) run.SetValue("1M1K", Convert.ToChar(34) + Application.ExecutablePath + Convert.ToChar(34));
                else run.DeleteValue("1M1K", false);
            }
            catch (Exception) { status.Text = "Windows could not update sign-in settings."; return; }
            await Dashboard();
        };
        edit.Click += async (_, _) => { editing = true; End(); Unregister(); Ready(); if (session == null) await Scan(); };
        forget.Click += (_, _) =>
        {
            if (MessageBox.Show("Remove this pairing on this PC?", "Forget device", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try { File.Delete(TrustFile); } catch (IOException) { status.Text = "Could not remove pairing."; return; }
            trusted = null; paused = true; End(); Unregister(); Ready(); status.Text = "Pair removed. Forget it on the other PC before pairing again.";
        };
        find.Click += async (_, _) => await Search();
        start.Click += async (_, _) =>
        {
            if (request != null) { request.TrySetResult(true); return; }
            paused = false; await Connect();
        };
        stop.Click += (_, _) => { paused = receiver && !active && request == null; End(); };
        Deactivate += (_, _) => { if (controlling) End(); };
        Shown += async (_, _) =>
        {
            await Scan();
            if (!closing && setup?.Name != null && ((receiver && setup.Alt != null) || (monitor.SelectedItem != null && source.SelectedItem != null && mainPort.SelectedItem != null))) await Dashboard();
        };
        FormClosing += (_, e) => { if (session != null || busy) { closing = true; e.Cancel = true; End(); } };
        FormClosed += (_, _) => { Unregister(); identity.Dispose(); };
        Ready();
    }
    void Unregister() { if (registered) Input.UnregisterHotKey(Handle, 1); registered = false; }
    async Task Dashboard()
    {
        editing = false; paused = false; Ready();
        if (receiver) _ = Connect();
        else if (trusted == null) await Search();
        else if (Register()) status.Text = "Ready. Press Alt+X to switch.";
    }
    bool Register()
    {
        if (!registered) registered = Input.RegisterHotKey(Handle, 1, 0x4001, 0x58);
        if (!registered) status.Text = "Alt+X is in use. Close older versions and retry.";
        return registered;
    }
    async Task Search()
    {
        if (busy || session != null) return;
        busy = true; Ready(); nearby.Items.Clear(); status.Text = "Looking for Alt PCs on this network…";
        try
        {
            var lan = Lan.List().FirstOrDefault() ?? throw new IOException("No local network.");
            var list = await Pairing.Search(lan, CancellationToken.None);
            nearby.Items.AddRange(list.ToArray()); if (list.Count > 0) nearby.SelectedIndex = 0;
            status.Text = list.Count == 0 ? "No Alt PC found. Open 1M1K on Alt and check the private network firewall." : "Choose your device and compare the six digits on both screens.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { busy = false; Ready(); if (closing) Close(); }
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
            var next = new Setup(receiver, m.Model, a, b, nickname.Text.Trim());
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
        digits.Visible = digits.Text.Length > 0;
        if (WindowState == FormWindowState.Normal)
        {
            int target = editing ? 690 : digits.Text.Length > 0 ? 525 : receiver && session != null && trusted == null ? 395 : !receiver && trusted == null ? 520 : 460;
            ClientSize = new Size(ClientSize.Width, Math.Min(Screen.FromControl(this).WorkingArea.Height - 60, target * DeviceDpi / 96));
        }
        configPage.Visible = editing; pairPage.Visible = !editing;
        configPage.Enabled = idle;
        headline.Text = editing ? "Set up this PC" : active ? "Sharing input" : request != null ? "Check the code" : receiver ? "Alt PC" : "Main PC";
        summary.Text = editing ? "Choose the monitor both PCs share. Confirm which cable belongs to each PC." : $"{setup?.Name}   /   {setup?.Model}   /   {MonitorProbe.Label(receiver ? setup!.Alt!.Value : setup!.Main!.Value)}";
        intro.Text = trusted != null ? "Paired with " + trusted.Name : receiver ? (session == null ? "Discovery stopped" : "Visible to nearby Main PCs") : "Nearby Alt PCs";
        nearby.Visible = find.Visible = !receiver && trusted == null && session == null;
        find.Enabled = nearby.Enabled = idle;
        start.Visible = idle || request != null;
        start.Text = request != null ? "Accept this PC" : receiver ? "Allow connections" : trusted == null ? "Connect" : "Switch    Alt + X";
        start.Enabled = request != null || idle && (receiver || trusted != null || nearby.Items.Count > 0);
        stop.Visible = session != null; stop.Text = request != null ? "Decline" : active ? "Return to Main" : "Stop";
        edit.Enabled = !busy && !active && request == null;
        forget.Visible = trusted != null && !active;
        if (editing && idle) status.Text = "The current input is detected automatically. On Alt, Main can be left blank.";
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
        request?.TrySetResult(false); router.Release(); session?.Cancel(); connection?.Dispose();
    }
    async Task Connect()
    {
        if (editing || busy || session != null || !Register()) return;
        var local = Lan.List().FirstOrDefault();
        if (local == null) { status.Text = "No private network available."; return; }
        var chosen = nearby.SelectedItem as Device;
        if (!receiver && trusted == null && chosen == null) { status.Text = "Choose an Alt PC."; return; }
        screen = monitor.SelectedItem as MonitorProbe.ScreenInfo;
        if (!receiver && (screen == null || source.SelectedItem is not Port || screen.Current != setup!.Main))
        {
            status.Text = "Select the Main input and rescan in Edit setup."; return;
        }
        dest = setup!.Alt!.Value;
        var savedPeer = trusted;
        session = new(); Ready(); string result = "Stopped. Reconnect when ready.";
        bool retry = false;
        try
        {
            var token = session.Token;
            TcpClient tcp;
            if (receiver)
            {
                status.Text = trusted == null ? "Waiting for a request. Only accept a code you see on your Main PC." : "Ready. Only your paired Main PC can switch here.";
                tcp = await Pairing.Accept(local, setup!.Name!, Pairing.Id(identity), token);
            }
            else
            {
                session.CancelAfter(12000);
                status.Text = "Finding your Alt PC…";
                if (savedPeer != null) chosen = (await Pairing.Search(local, token, savedPeer.Id)).FirstOrDefault();
                if (chosen == null || !local.Allows(chosen.Address)) throw new IOException("Alt PC is offline. Open 1M1K there and retry.");
                tcp = new TcpClient(new IPEndPoint(local.Address, 0));
                try { await tcp.ConnectAsync(chosen.Address, Pairing.Port, token); } catch { tcp.Dispose(); throw; }
            }
            retry = receiver;
            session.CancelAfter(12000);
            using var link = new Link(tcp, savedPeer?.Id ?? (receiver ? null : chosen?.Id));
            await link.Authenticate(receiver, identity, token);
            var remote = await link.Identify(receiver, setup!.Name!, savedPeer?.Id, token);
            if (!receiver && savedPeer == null && remote.Name != chosen?.Name) throw new IOException("Device name changed. Refresh nearby PCs.");
            await link.CheckMonitor(setup.Model, dest, token);
            if (savedPeer == null)
            {
                session.CancelAfter(60000);
                digits.Text = remote.Digits.Insert(3, "   ");
                Ready();
                intro.Text = remote.Name;
                if (receiver)
                {
                    request = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    Ready();
                    intro.Text = remote.Name; status.Text = "Accept only if both codes match. This grants keyboard and mouse access until you forget this PC.";
                    Activate();
                    if (!await request.Task.WaitAsync(token)) throw new IOException("Request declined.");
                }
                else
                {
                    status.Text = "Check this code on Alt, then click Accept there. Stop if different.";
                }
            }
            await link.Confirm(true, token);
            token.ThrowIfCancellationRequested();
            if (savedPeer == null)
            {
                var approved = new Peer(remote.Name, remote.Id);
                File.WriteAllText(TrustFile + ".tmp", JsonSerializer.Serialize(approved));
                File.Move(TrustFile + ".tmp", TrustFile, true); trusted = approved;
                result = "Paired. Press Alt+X on Main to switch.";
                return;
            }
            session.CancelAfter(Timeout.Infinite);
            connection = link;
            if (!receiver)
            {
                await Switch(); if (!controlling) return;
            }
            else { active = true; Ready(); status.Text = "Connected to " + remote.Name + ". Alt+X stops access."; }
            bool started = false;
            await connection.Pump(msg =>
            {
                if (!receiver) throw new IOException("Unexpected input.");
                if (msg[0] == 5) { started = true; return; }
                if (!started) throw new IOException("Input outside session.");
                router.Apply(msg);
            }, token);
        }
        catch (Exception e)
        {
            if (!paused) result = session.IsCancellationRequested ? "Session ended." : e is System.Security.Authentication.AuthenticationException ? "Device verification failed. Check the pairing on both PCs." : e.Message;
        }
        finally
        {
            digits.Text = ""; request = null;
            End(); while (busy) await Task.Delay(50);
            if (active && !receiver && screen != null)
            {
                status.Text = "Restoring monitor input…";
                try { await Task.Run(() => MonitorProbe.Scan(screen.Model, dest, screen.Current)); }
                catch { result = "Could not restore via DDC. Use the monitor input button to select " + MonitorProbe.Label(screen.Current); }
            }
            active = false; connection = null; session.Dispose(); session = null;
            if (paused || editing) Unregister();
            Ready(); status.Text = result;
            if (closing) Close();
            else if (retry && !paused && !editing) { await Task.Delay(400); if (!IsDisposed && !paused && !editing && !closing && session == null) _ = Connect(); }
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
            controlling = true; Ready(); saved = Cursor.Position;
            Cursor.Clip = new Rectangle(PointToScreen(new Point(8, 8)), new Size(1, 1)); Cursor.Hide();
            connection.Send(Input.Packet(5, 0, 0)); status.Text = "SHARING INPUT   /   Alt+X or Escape returns. Losing focus stops sharing.";
        }
        catch (Exception e) { status.Text = e.Message; End(); }
        finally { busy = false; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && registered) { if (session != null) { paused = receiver && !active; End(); } else if (!receiver && trusted != null) _ = Connect(); }
        if (m.Msg == 0xff && controlling && m.WParam == IntPtr.Zero) router.Read(m.LParam, connection!.Send, End);
        base.WndProc(ref m);
    }
}
