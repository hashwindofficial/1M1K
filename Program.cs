using System.Net;
using System.Drawing;
using System.Security.Cryptography.X509Certificates;

class MainWindow : Form
{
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
        ApplicationConfiguration.Initialize(); Application.Run(new MainWindow());
    }
    public MainWindow()
    {
        Text = "1M1K   /   One Mouse, One Keyboard";
        ClientSize = new Size(540, 735); MinimumSize = new Size(540, 520);
        BackColor = Color.FromArgb(19, 23, 30); ForeColor = Color.WhiteSmoke; Font = new Font("Segoe UI", 10);
        Padding = new Padding(20); Controls.Add(fields);
        void Add(Control c, int width = 460) { c.Width = width; fields.Controls.Add(c); }
        void Field(string label, Control c) { Add(new Label { Text = label, Height = 22, ForeColor = Color.LightSteelBlue }); Add(c); }
        Add(new Label { Text = "1M1K    /    Local switch", Font = new Font("Segoe UI", 18, FontStyle.Bold), Height = 44 });
        Field("This PC", role); role.Items.AddRange(["Controller  ·  share my mouse and keyboard", "Receiver  ·  accept input from my paired PC"]);
        Field("Local network address", lan); lan.Items.AddRange(Lan.List()); if (lan.Items.Count > 0) lan.SelectedIndex = 0;
        mine.Text = Link.Pin(identity);
        Field("This PC’s session fingerprint  ·  copy to the other PC", mine);
        Field("Other PC’s local IPv4 address", peer);
        Field("Other PC’s fingerprint  ·  verify directly on its screen", pin);
        Field("Shared display  ·  controller only", monitor);
        Field("Receiver input  ·  verify the cable before switching", source);
        var actions = new FlowLayoutPanel { Height = 52, WrapContents = false }; Add(actions, 480);
        foreach (var b in new[] { scan, start, stop })
        {
            b.Size = new Size(146, 42); b.FlatStyle = FlatStyle.Flat; b.ForeColor = Color.White; b.BackColor = Color.FromArgb(42, 55, 71); actions.Controls.Add(b);
        }
        start.BackColor = Color.FromArgb(18, 105, 85); stop.Enabled = false; Add(status);
        monitor.SelectedIndexChanged += (_, _) =>
        {
            source.Items.Clear();
            if (monitor.SelectedItem is MonitorProbe.ScreenInfo m)
                foreach (var id in m.Sources.Where(x => x != m.Current)) source.Items.Add(new Port(id));
        };
        role.SelectedIndexChanged += (_, _) => { receiver = role.SelectedIndex == 1; Ready(); };
        role.SelectedIndex = 0;
        scan.Click += async (_, _) => await Scan();
        Shown += async (_, _) => await Scan();
        start.Click += async (_, _) => { if (connection == null) await Connect(); else await Switch(); };
        stop.Click += (_, _) => End();
        Deactivate += (_, _) => { if (controlling) End(); };
        FormClosing += (_, e) => { if (session != null || busy) { closing = true; e.Cancel = true; End(); } };
        FormClosed += (_, _) => identity.Dispose();
    }
    record Port(uint Id) { public override string ToString() => MonitorProbe.Label(Id); }
    void Ready()
    {
        bool idle = session == null && !busy;
        role.Enabled = peer.Enabled = pin.Enabled = lan.Enabled = idle;
        monitor.Enabled = source.Enabled = scan.Enabled = idle && !receiver;
        stop.Enabled = session != null; start.Enabled = idle || (!receiver && connection != null && !busy && !active);
        start.Text = receiver ? "Allow once" : connection != null ? "Switch · Alt+X" : "Connect";
        if (idle) status.Text = receiver ? "Only allow a trusted PC. It can type and click on this desktop. Alt+X stops access." : "Choose the shared screen and receiver input. Allow on the receiver first. Alt+X switches after connection.";
    }
    async Task Scan()
    {
        busy = true; Ready(); monitor.Items.Clear(); source.Items.Clear(); status.Text = "Reading DDC inputs…";
        string? error = null;
        try { var screens = await Task.Run(() => MonitorProbe.Scan()); monitor.Items.AddRange(screens.ToArray()); if (screens.Count == 0) error = "No supported display. Check DDC/CI."; }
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
        if (lan.SelectedItem is not Lan local || !IPAddress.TryParse(peer.Text.Trim(), out var ip) || !local.Allows(ip)) { status.Text = "Choose a local address and enter a peer on the same private subnet."; return; }
        var key = pin.Text.Trim().ToUpperInvariant();
        if (key.Length != 32 || !key.All(Uri.IsHexDigit) || key == mine.Text) { status.Text = "Enter the other PC’s 32-character fingerprint."; return; }
        screen = monitor.SelectedItem as MonitorProbe.ScreenInfo;
        if (!receiver && (screen == null || source.SelectedItem is not Port)) { status.Text = "Choose the shared monitor and alternate input."; return; }
        if (!receiver) dest = ((Port)source.SelectedItem!).Id;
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
