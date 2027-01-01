using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Drawing;
using System.Security.Cryptography.X509Certificates;

sealed class TrayRenderer : ToolStripProfessionalRenderer
{
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        using var fill = new SolidBrush(e.Item.Selected ? Color.FromArgb(68, 68, 68) : Color.FromArgb(36, 36, 36));
        e.Graphics.FillRectangle(fill, new Rectangle(Point.Empty, e.Item.Size));
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = Color.WhiteSmoke;
        base.OnRenderItemText(e);
    }
}

// Avoid the system disabled-text brush on dark panels.
sealed class DarkLabel : Label
{
    public DarkLabel() { ForeColor = Color.WhiteSmoke; UseMnemonic = false; }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled) { base.OnPaint(e); return; }
        var flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        flags |= TextAlign == ContentAlignment.BottomLeft ? TextFormatFlags.Bottom : TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.Silver, flags);
    }
}

sealed class ActionButton : Button
{
    bool hover, pressed;
    protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = pressed = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; base.OnMouseUp(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Color.Black);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var rect = new RectangleF(1, 1, Width - 2, Height - 2);
        var radius = new SizeF(14, 14);
        using var fill = new SolidBrush(!Enabled ? Color.FromArgb(30, 30, 30) : pressed ? FlatAppearance.MouseDownBackColor : hover ? FlatAppearance.MouseOverBackColor : BackColor);
        g.FillRoundedRectangle(fill, rect, radius);
        using var edge = new Pen(Focused && ShowFocusCues ? Color.White : Color.FromArgb(38, Color.White), 1);
        g.DrawRoundedRectangle(edge, rect, radius);
        TextRenderer.DrawText(g, Text.Replace("&&", "&"), Font, ClientRectangle, !Enabled ? Color.Silver : fill.Color.GetBrightness() > .55f ? Color.Black : Color.WhiteSmoke, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}
static class Updates
{
    const string Repo = "hashwindofficial/1M1K";
    const string Asset = "1M1K-Setup-win-x64.exe";
    public static readonly Version Current = new("0.4.1");
    public static async Task<(Version Version, string Url, string Digest)> Latest(HttpClient client)
    {
        client.DefaultRequestHeaders.UserAgent.ParseAdd("1M1K/" + Current);
        using var doc = JsonDocument.Parse(await client.GetStringAsync($"https://api.github.com/repos/{Repo}/releases?per_page=100"));
        var choices = new List<(Version Version, string Url, string Digest)>();
        foreach (var release in doc.RootElement.EnumerateArray())
        {
            if (release.GetProperty("draft").GetBoolean()) continue;
            var tag = release.GetProperty("tag_name").GetString() ?? "";
            if (!System.Text.RegularExpressions.Regex.IsMatch(tag, @"^v[0-9]+\.[0-9]+\.[0-9]+(-preview)?$") ||
                !Version.TryParse(tag[1..].Split('-')[0], out var v)) continue;
            var url = $"https://github.com/{Repo}/releases/download/{tag}/{Asset}";
            foreach (var file in release.GetProperty("assets").EnumerateArray())
                if (file.GetProperty("browser_download_url").GetString() == url && file.TryGetProperty("digest", out var digest)
                    && digest.GetString() is string hash && hash.StartsWith("sha256:"))
                    choices.Add((v, url, hash));
        }
        if (choices.Count == 0) throw new IOException("No verified installer available.");
        return choices.OrderByDescending(x => x.Version).First();
    }
    public static async Task<string> Download(HttpClient client, string url, string digest)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("1M1K-").FullName, Asset);
        try
        {
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, true);
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();
            using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await response.Content.CopyToAsync(file, limit.Token);
            file.Position = 0;
            var sha = await System.Security.Cryptography.SHA256.HashDataAsync(file, limit.Token);
            if (!string.Equals("sha256:" + Convert.ToHexString(sha), digest, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Installer checksum mismatch.");
            return path;
        }
        catch { File.Delete(path); throw; }
    }
}
partial class MainWindow : Form
{
    readonly NotifyIcon tray = new() { Text = "C2K OneBridge   |   Alt + X" };
    void Reveal()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }
    readonly ActionButton update = new();
    bool updating, fromTray;
    bool CanUpdate => !active && !busy && !closing && request == null && (session == null || receiver);
    async Task UpdateApp()
    {
        if (updating || !CanUpdate) return;
        updating = true; update.Enabled = false; update.Text = "Checking";
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(4) };
            var release = await Updates.Latest(client);
            if (IsDisposed || !CanUpdate) return;
            if (release.Version <= Updates.Current) { MessageBox.Show(this, "You have the latest setup.", "C2K OneBridge"); return; }
            if (MessageBox.Show(this, $"Download and run C2K OneBridge {release.Version} from GitHub? Setup will close this app. Preview installers are unsigned.", "Update C2K OneBridge", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes || !CanUpdate) return;
            update.Text = "Loading";
            var path = await Updates.Download(client, release.Url, release.Digest);
            if (IsDisposed || !CanUpdate) { File.Delete(path); return; }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            Close();
        }
        catch (Exception ex) { if (!IsDisposed) MessageBox.Show(this, ex.Message, "Update failed"); }
        finally { updating = false; if (!IsDisposed) { update.Text = "Update"; update.Enabled = CanUpdate; } }
    }
    readonly ComboBox mainPort = Picker();
    readonly ActionButton save = new() { Text = "Save setup", Height = 34 };
    record Setup(bool IsAlt, string Model, uint? Main, uint? Alt, string? Name = null, bool NativeAlt = false, bool CopyText = false);
    static string Config => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "1M1K", "setup.json");
    Setup? setup;
    readonly ComboBox role = Picker(), nearby = Picker(), monitor = Picker(), source = Picker();
    readonly TextBox nickname = new() { MaxLength = 24 };
    readonly ActionButton edit = new(), forget = new(), find = new();
    readonly MonoToggle nativeAlt = new() { Text = "Shared display only  /  native + max Hz" };
    readonly MonoToggle startup = new() { Text = "↗  Open C2K OneBridge at sign-in", Height = 32 };
    readonly DarkLabel digits = new() { TextAlign = ContentAlignment.MiddleCenter, BackColor = Slate, ForeColor = Ink, Font = new Font("Consolas", 30, FontStyle.Bold) };
    readonly MatrixHeading headline = new();
    readonly FlowLayoutPanel actionsPanel = new() { WrapContents = false };
    readonly DeviceStrip devices = new();
    readonly DarkLabel summary = new(), intro = new();
    readonly FlowLayoutPanel configPage = Stack(), pairPage = Stack();
    static FlowLayoutPanel Stack() => new() { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = Padding.Empty };
    record Peer(string Name, string Id);
    Peer? trusted;
    static string TrustFile => Path.Combine(Pairing.Folder, "pair.json");
    bool editing = true, paused;
    TaskCompletionSource<bool>? request;
    static readonly Color Ink = Color.FromArgb(248, 248, 248), Night = Color.FromArgb(10, 10, 10), Slate = Color.FromArgb(36, 36, 36);

    readonly ActionButton start = new() { Text = "Connect" }, stop = new() { Text = "Stop" }, scan = new() { Text = "Scan displays" };
    readonly DarkLabel status = new() { AutoSize = false, Height = 84, ForeColor = Color.FromArgb(205, 205, 205) };
    readonly X509Certificate2 identity = Pairing.LocalIdentity();
    readonly Input router = new();
    readonly FlowLayoutPanel fields = new() { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    CancellationTokenSource? session;
    Link? connection;
    bool controlling, active, busy, closing, receiver, registered;
    MonitorProbe.ScreenInfo? screen;
    uint dest;
    Point saved;
    static ComboBox Picker()
    {
        var box = new MonoList { DropDownStyle = ComboBoxStyle.DropDownList, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 30, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat };
        box.DpiChangedAfterParent += (_, _) => box.ItemHeight = 30 * box.DeviceDpi / 96;
        box.DrawItem += (_, e) =>
        {
            bool highlighted = e.State.HasFlag(DrawItemState.Selected) && !e.State.HasFlag(DrawItemState.ComboBoxEdit);
            using var bg = new SolidBrush(highlighted ? Color.FromArgb(70, 70, 70) : Slate);
            e.Graphics.FillRectangle(bg, e.Bounds);
            if (e.Index < 0 || e.Index >= box.Items.Count) return;
            TextRenderer.DrawText(e.Graphics, box.GetItemText(box.Items[e.Index]), box.Font, Rectangle.Inflate(e.Bounds, -8, 0), Color.White, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        return box;
    }
    [STAThread]
    static void Main(string[] args)
    {
        if (args.Contains("--check-update"))
        {
            using var client = new HttpClient();
            var latest = Updates.Latest(client).GetAwaiter().GetResult();
            Console.WriteLine(latest.Version);
            var path = Updates.Download(client, latest.Url, latest.Digest).GetAwaiter().GetResult();
            File.Delete(path);
            return;
        }
        if (args.Contains("--check-delay")) { Checks.Run(65000).GetAwaiter().GetResult(); return; }
        if (args.Contains("--check")) { Checks.Run().GetAwaiter().GetResult(); return; }
        ApplicationConfiguration.Initialize();
        if (args.Contains("--check-display"))
        {
            using var view = new MainWindow();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var screens = MonitorProbe.Scan();
            Console.WriteLine($"Scan {clock.ElapsedMilliseconds} ms");
            if (screens.Count == 0) throw new IOException("No displays");
            view.monitor.Items.AddRange(screens.ToArray());
            foreach (var m in screens)
            {
                view.monitor.SelectedItem = m;
                if (view.mainPort.Items.Count != m.Sources.Length || view.source.Items.Count != m.Sources.Length + (view.receiver ? 0 : 1)) throw new IOException("Source list mismatch");
                Console.WriteLine(m);
                if (screens.Count(x => x.Model == m.Model) == 1)
                {
                    clock.Restart();
                    var current = MonitorProbe.Scan(m.Model, m.Current, m.Current);
                    Console.WriteLine($"Input check {clock.ElapsedMilliseconds} ms");
                }
            }
            if (view.setup != null)
            {
                view.monitor.SelectedItem = screens.Single(x => x.Model == view.setup.Model);
                if (view.receiver != view.setup.IsAlt || (view.source.SelectedItem as Port)?.Id != view.setup.Alt) throw new IOException("Role restore failed");
            }
            return;
        }
        using var mutex = new Mutex(true, @"Local\OneMouseOneKeyboard.UI", out bool first);
        if (!first) { MessageBox.Show("C2K OneBridge is already running. Open its existing window.", "C2K OneBridge"); return; }
        Application.Run(new MainWindow());
    }
    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = 1, caption = 0x0b0b0b;
        DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(Handle, 35, ref caption, sizeof(int));
    }
    public MainWindow()
    {
        Text = "C2K OneBridge"; FormBorderStyle = FormBorderStyle.None;
        ClientSize = new Size(506, 740); MinimumSize = new Size(506, 435);
        BackColor = Night; ForeColor = Color.WhiteSmoke; Font = new Font("Consolas", 10);
        Padding = new Padding(33, 6, 22, 8); Controls.Add(fields);
        void Row(Control parent, Control item, int height, int width = 432)
        {
            item.Size = new Size(width, height); item.Margin = new Padding(2, 3, 2, 4); parent.Controls.Add(item);
        }
        void Caption(Control panel, string text, Control control)
        {
            Row(panel, new DarkLabel { Text = text, Font = new Font("Consolas", 10), ForeColor = Color.FromArgb(210, 210, 210), TextAlign = ContentAlignment.BottomLeft }, 19);
            control.BackColor = Slate; control.ForeColor = Color.White;
            if (control is ComboBox combo) combo.FlatStyle = FlatStyle.Flat;
            control.Font = new Font("Consolas", 11); if (control == nickname)
            {
                var holder = new Panel { BackColor = Slate, Padding = new Padding(10, 8, 10, 6) };
                nickname.Dock = DockStyle.Fill;
                holder.Controls.Add(nickname);
                Row(panel, holder, 36);
            }
            else Row(panel, control, 35);
        }
        void Style(Button b, string title, bool primary = false)
        {
            b.Cursor = Cursors.Hand;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(212, 212, 212) : Color.FromArgb(56, 56, 56);
            b.FlatAppearance.MouseDownBackColor = primary ? Color.Silver : Color.FromArgb(72, 72, 72);
            b.Text = title; b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0;
            b.BackColor = primary ? Ink : Slate; b.ForeColor = primary ? Night : Color.WhiteSmoke; b.Font = new Font("Consolas", 11);
        }
        var banner = new Panel { BackColor = Night };
        var mark = new MatrixHeading { Text = "C2K OneBridge", Bounds = new Rectangle(0, 5, 194, 37) };
        var version = new DarkLabel { Text = "v" + Updates.Current, ForeColor = Color.Silver, Bounds = new Rectangle(205, 13, 65, 23) };
        banner.Controls.AddRange([mark, version]);
        Point? drag = null;
        foreach (Control c in new Control[] { banner, mark, version })
        {
            c.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) drag = new Point(Cursor.Position.X - Left, Cursor.Position.Y - Top); };
            c.MouseMove += (_, e) => { if (drag is Point d && e.Button == MouseButtons.Left) Location = new Point(Cursor.Position.X - d.X, Cursor.Position.Y - d.Y); };
            c.MouseUp += (_, _) => drag = null;
        }
        panelHeader(banner);
        void panelHeader(Panel host)
        {
            var mini = new ActionButton { AccessibleName = "Minimize to tray" };
            var quit = new ActionButton { AccessibleName = "Exit" };
            Style(update, "Update"); Style(mini, "−"); Style(quit, "×");
            update.Bounds = new Rectangle(272, 5, 80, 33); mini.Bounds = new Rectangle(356, 5, 36, 33); quit.Bounds = new Rectangle(396, 5, 36, 33);
            mini.Click += (_, _) => WindowState = FormWindowState.Minimized; quit.Click += (_, _) => Close();
            host.Controls.AddRange([update, mini, quit]); host.Height = 48; host.Dock = DockStyle.Top;
            Controls.Add(host);
        }
        update.Click += async (_, _) => await UpdateApp();
        headline.Font = new Font("Consolas", 18); Row(fields, headline, 36);
        summary.ForeColor = Color.FromArgb(210, 210, 210); Row(fields, summary, 26);
        Row(fields, devices, 148);
        status.Padding = new Padding(0, 4, 0, 0);
        status.BackColor = Night; status.Font = new Font("Consolas", 9);
        status.TextAlign = ContentAlignment.MiddleLeft;
        nickname.BorderStyle = BorderStyle.None;
        fields.Controls.Add(configPage);
        var pc = new Panel();
        Row(configPage, pc, 58);
        pc.Paint += (_, e) =>
        {
            float k = pc.DeviceDpi / 96f; e.Graphics.ScaleTransform(k, k);
            using var pen = new Pen(Color.WhiteSmoke, 2);
            e.Graphics.DrawRectangle(pen, 3, 10, 41, 27); e.Graphics.DrawLine(pen, 24, 37, 24, 44); e.Graphics.DrawLine(pen, 14, 44, 34, 44);
        };
        var pcName = new MatrixHeading { Bounds = new Rectangle(57, 3, 275, 28) };
        nickname.Bounds = new Rectangle(57, 6, 271, 24); nickname.BackColor = Slate; nickname.ForeColor = Ink; nickname.Visible = false;
        var rename = new ActionButton { Bounds = new Rectangle(339, 9, 92, 35) }; Style(rename, "Rename");
        nickname.TextChanged += (_, _) => pcName.Text = nickname.Text;
        rename.Click += (_, _) => { nickname.Visible = !nickname.Visible; pcName.Visible = !nickname.Visible; rename.Text = nickname.Visible ? "Done" : "Rename"; if (nickname.Visible) { nickname.Focus(); nickname.SelectAll(); } };
        pc.Controls.AddRange([pcName, nickname, rename, new DarkLabel { Text = $"Windows {Environment.OSVersion.Version.Build}  /  {Environment.ProcessorCount} logical CPUs", ForeColor = Color.Silver, Bounds = new Rectangle(57, 33, 278, 20) }]);
        Caption(configPage, "This PC", role);
        role.Items.AddRange(["Main PC  /  send input", "Alt PC  /  receive input"]);
        var sharing = new FlowLayoutPanel { WrapContents = false };
        Row(configPage, sharing, 32);
        sharing.Controls.Add(new DarkLabel { Text = "Keyboard + mouse", Width = 163, Height = 30, TextAlign = ContentAlignment.MiddleLeft });
        copyText.Width = 244; copyText.Height = 30; sharing.Controls.Add(copyText);
        Row(configPage, new DarkLabel { Text = "Sync Main text on switch, then new copies both ways.", Font = new Font("Consolas", 9), ForeColor = Color.Silver }, 19);
        Caption(configPage, "Shared display", monitor);
        var cables = new FlowLayoutPanel { WrapContents = false };
        Row(configPage, cables, 69, 436);
        foreach (var (label, box) in new[] { ("Main PC cable", mainPort), ("Alt PC cable", source) })
        {
            var col = Stack(); Caption(col, label, box); foreach (Control item in col.Controls) item.Width = 211; cables.Controls.Add(col);
            box.SelectedIndexChanged += (_, _) =>
            {
                if (box == mainPort) wire.Main = box.SelectedItem?.ToString() ?? "Main"; else wire.Alt = box.SelectedItem?.ToString() ?? "Alt";
                wire.Pulse();
            };
        }
        Row(configPage, wire, 32);
        Row(configPage, nativeAlt, 30);
        Row(configPage, startup, 29);
        var configActions = new FlowLayoutPanel { WrapContents = false }; Row(configPage, configActions, 58, 436);
        Style(scan, "↻ Rescan"); Style(save, "Save and continue  →", true);
        Row(configActions, scan, 46, 128); Row(configActions, save, 46, 296);
        fields.Controls.Add(pairPage);
        intro.ForeColor = Ink; intro.Font = new Font("Consolas", 11); Row(pairPage, intro, 36); Row(pairPage, digits, 78);
        nearby.Font = new Font("Consolas", 11); nearby.FlatStyle = FlatStyle.Flat; nearby.BackColor = Slate; nearby.ForeColor = Color.White;
        Row(pairPage, nearby, 38);
        Style(find, "Refresh nearby PCs"); Row(pairPage, find, 36);
        Style(start, "Connect", true); Row(pairPage, start, 52);
        Style(stop, "Cancel"); Row(pairPage, stop, 40);
        var actions = actionsPanel;
        Row(pairPage, actions, 48, 436);
        Style(edit, "Edit setup"); Row(actions, edit, 40, 210);
        Style(forget, "Forget device"); forget.ForeColor = Color.Silver; Row(actions, forget, 40, 210);
        Row(fields, status, 76);
        try
        {
            if (File.Exists(Config)) setup = JsonSerializer.Deserialize<Setup>(File.ReadAllText(Config));
            if (File.Exists(TrustFile)) trusted = JsonSerializer.Deserialize<Peer>(File.ReadAllText(TrustFile));
        }
        catch (Exception) { trusted = null; setup = null; }
        nativeAlt.Checked = setup?.NativeAlt == true;
        nickname.Text = setup?.Name ?? Environment.MachineName; copyText.Checked = setup?.CopyText == true;
        using (var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
            startup.Checked = run?.GetValue("1M1K") != null;
        monitor.SelectedIndexChanged += (_, _) => Populate();
        role.SelectedIndexChanged += (_, _) => { receiver = role.SelectedIndex == 1; Populate(); Ready(); };
        if (setup != null) role.SelectedIndex = setup.IsAlt ? 1 : 0;
        scan.Click += async (_, _) => { scan.Text = "Scanning"; wire.Pulse(); try { await Scan(); } finally { scan.Text = "↻ Rescan"; } };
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
            wire.Pulse(); await Dashboard();
        };
        edit.Click += async (_, _) => { editing = true; End(); Unregister(); Ready(); if (session == null) await Scan(); };
        forget.Click += (_, _) =>
        {
            if (MessageBox.Show("Remove this pairing on this PC?", "Forget device", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try
            {
                if (setup?.CopyText == true)
                {
                    var safe = setup with { CopyText = false };
                    File.WriteAllText(Config + ".tmp", JsonSerializer.Serialize(safe));
                    File.Move(Config + ".tmp", Config, true);
                    setup = safe; copyText.Checked = false;
                }
                File.Delete(TrustFile);
            }
            catch (Exception) { status.Text = "Could not remove pairing."; return; }
            peerDisplays = null; trusted = null; paused = true; End(); Unregister(); Ready(); status.Text = "Pair removed. Forget it on the other PC before pairing again.";
        };
        find.Click += async (_, _) => await Search();
        start.Click += async (_, _) =>
        {
            if (request != null) { request.TrySetResult(true); return; }
            paused = false; await Connect();
        };
        stop.Click += (_, _) => { paused = receiver && !active && request == null; End(); };
        var menu = new ContextMenuStrip { BackColor = Slate, ForeColor = Ink, ShowImageMargin = false, Renderer = new TrayRenderer() };
        menu.Items.Add("Open C2K OneBridge", null, (_, _) => Reveal());
        menu.Items.Add("About C2K OneBridge", null, (_, _) => MessageBox.Show($"C2K OneBridge {Updates.Current} Preview\nCS2Kitchen", "About C2K OneBridge"));
        menu.Items.Add("Exit", null, (_, _) => Close());
        tray.ContextMenuStrip = menu;
        tray.Icon = Icon;
        tray.DoubleClick += (_, _) => Reveal();
        Shown += (_, _) => tray.Visible = true;
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Minimized && !closing && tray.Visible)
            {
                if (controlling) End();
                Hide();
            }
        };
        Deactivate += (_, _) => { if (controlling) End(); };
        Shown += async (_, _) =>
        {
            RestoreDisplays();
            if (receiver && setup?.Name != null && setup.Alt != null && source.SelectedItem != null)
            {
                await Dashboard();
                return;
            }
            await Scan();
            if (!closing && setup?.Name != null && setup.Alt != null && (receiver || setup.Main != null)) await Dashboard();
        };
        FormClosing += (_, e) => { if (session != null || busy) { closing = true; e.Cancel = true; End(); } };
        FormClosed += (_, _) => { tray.Visible = false; tray.Dispose(); menu.Dispose(); Unregister(); MonitorProbe.Release(); identity.Dispose(); };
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
            status.Text = list.Count == 0 ? "No Alt PC found. Open C2K OneBridge on Alt and check the private network firewall." : "Choose your device and compare the six digits on both screens.";
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { busy = false; Ready(); if (closing) Close(); }
    }
    record Port(uint Id) { public override string ToString() => Id == 0 ? "From Alt PC" : MonitorProbe.Label(Id); }
    void Populate()
    {
        mainPort.Items.Clear(); source.Items.Clear();
        if (monitor.SelectedItem is not MonitorProbe.ScreenInfo m) return;
        foreach (var id in m.Sources) { mainPort.Items.Add(new Port(id)); source.Items.Add(new Port(id)); }
        if (!receiver) source.Items.Add(new Port(0));
        if (setup?.Model == m.Model)
        {
            if (setup.Main is uint a) mainPort.SelectedItem = new Port(a);
            if (setup.Alt is uint b) source.SelectedItem = new Port(b);
        }
        if (role.SelectedIndex >= 0) Guide();
        if (!receiver && source.SelectedIndex < 0) source.SelectedItem = new Port(0);
        status.Text = MatchHint();
    }
    bool SaveSetup()
    {
        var a = (mainPort.SelectedItem as Port)?.Id;
        var b = (source.SelectedItem as Port)?.Id;
        if (receiver && b == 0) { status.Text = "Choose the physical Alt cable."; return false; }
        if (role.SelectedIndex < 0) { status.Text = "Choose Main PC or Alt PC."; return false; }
        if (monitor.SelectedItem is not MonitorProbe.ScreenInfo m || monitor.Items.Cast<MonitorProbe.ScreenInfo>().Count(x => x.Model == m.Model) != 1)
        {
            status.Text = "Select a uniquely identifiable shared monitor."; return false;
        }
        if (a == b || b == null || (!receiver && a == null)) { status.Text = "Choose different ports for Main and Alt. On Alt you can leave Main blank."; return false; }
        if (!receiver && a != m.Current && !(setup?.Model == m.Model && setup.Main == a && setup.Alt == b)) { status.Text = "Display the Main PC on this monitor and rescan before connecting."; return false; }
        try
        {
            var next = new Setup(receiver, m.Model, a, b, nickname.Text.Trim(), receiver && nativeAlt.Checked, copyText.Checked);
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
        update.Enabled = !updating && CanUpdate;
        digits.Visible = digits.Text.Length > 0;
        if (WindowState == FormWindowState.Normal)
        {
            int target = editing ? (receiver ? 742 : 705) : digits.Text.Length > 0 ? 544 : receiver && session != null && trusted == null ? 586 : !receiver && trusted == null ? 658 : active ? 485 : 554;
            ClientSize = new Size(ClientSize.Width, Math.Min(Screen.FromControl(this).WorkingArea.Height - 60, target * DeviceDpi / 96));
        }
        devices.Visible = !editing && !digits.Visible;
        if (devices.Visible && setup != null)
        {
            var local = monitor.Items.Cast<MonitorProbe.ScreenInfo>().FirstOrDefault(m => m.Model != setup.Model);
            devices.SetDevices(setup.Model, local?.Model ?? "", active ? "On Alt PC" : trusted == null ? "Not paired" : "On Main PC");
        }
        configPage.Visible = editing; pairPage.Visible = !editing;
        nativeAlt.Visible = receiver;
        // Keep labels and the rename field readable while a rescan is running.
        foreach (Control field in new Control[] { role, monitor, mainPort, source, copyText, nativeAlt, startup, scan, save })
            field.Enabled = idle;
        nickname.ReadOnly = !idle;
        headline.Text = editing ? "Device setup" : active ? "Alt in control" : digits.Text.Length > 0 ? (receiver ? "Do the codes match?" : "Approve on Alt PC") : receiver ? "Alt PC" : "Main PC";
        summary.Text = editing ? "Choose the screen that switches between PCs." : $"{setup?.Name}   /   {setup?.Model}   /   {MonitorProbe.Label(receiver ? setup!.Alt!.Value : setup!.Main!.Value)}";
        intro.Text = trusted != null ? "Paired with " + trusted.Name : receiver ? (session == null ? "Discovery stopped" : "Visible to nearby Main PCs") : "Nearby Alt PCs";
        nearby.Visible = find.Visible = !receiver && trusted == null && session == null;
        find.Enabled = nearby.Enabled = idle;
        start.Visible = idle || request != null;
        start.Text = request != null ? "Accept matching code" : receiver ? "Allow connections" : trusted == null ? "Connect" : "Switch to Alt PC     ·     Alt + X";
        start.Enabled = request != null || idle && (receiver || trusted != null || nearby.Items.Count > 0);
        stop.Visible = session != null; stop.Text = request != null ? "Decline" : active ? "Return to Main" : receiver ? "Pause connections" : "Cancel";
        edit.Visible = !digits.Visible && !active; actionsPanel.Visible = !digits.Visible && !active; edit.Width = (trusted == null ? 426 : 210) * DeviceDpi / 96; edit.Enabled = !busy && !active && request == null;
        forget.Visible = trusted != null && !active;
        if (editing && idle) status.Text = MatchHint();
    }
    static string DisplayCache => Path.Combine(Pairing.Folder, "displays.json");
    void RestoreDisplays()
    {
        try
        {
            if (!File.Exists(DisplayCache)) return;
            var cached = JsonSerializer.Deserialize<MonitorProbe.ScreenInfo[]>(File.ReadAllText(DisplayCache));
            if (cached == null || cached.Any(m => m?.Sources == null || !m.Sources.Contains(m.Current))) return;
            monitor.Items.AddRange(cached);
            if (cached.Count(m => m.Model == setup?.Model) == 1) monitor.SelectedItem = cached.First(m => m.Model == setup!.Model);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
    }
    async Task Scan()
    {
        busy = true; Ready();
        status.Text = monitor.Items.Count == 0 ? "Detecting displays and cables…" : "Checking saved displays and cables…";
        var previous = (monitor.SelectedItem as MonitorProbe.ScreenInfo)?.Model ?? setup?.Model;
        string? error = null;
        try
        {
            var screens = await Task.Run(() => MonitorProbe.Scan());
            monitor.Items.Clear(); source.Items.Clear(); mainPort.Items.Clear();
            monitor.Items.AddRange(screens.ToArray());
            if (screens.Count > 0)
            {
                try { File.WriteAllText(DisplayCache, JsonSerializer.Serialize(screens)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            var matches = screens.Where(m => m.Model == previous).ToList();
            var common = screens.Where(m => peerDisplays?.ContainsKey(m.Model.ToUpperInvariant()) == true).ToList();
            if (editing && common.Count == 1 && !common.Any(m => m.Model == previous)) monitor.SelectedItem = common[0];
            else if (matches.Count == 1) monitor.SelectedItem = matches[0];
            else if (screens.Count == 1 && setup == null) monitor.SelectedIndex = 0; if (screens.Count == 0) error = "No supported display. Check DDC/CI.";
        }
        catch (Exception e) { monitor.Items.Clear(); source.Items.Clear(); mainPort.Items.Clear(); error = e.Message; }
        busy = false; Ready(); if (error != null) status.Text = error; if (closing) Close();
    }
    void End()
    {
        if (watching) { watching = false; RemoveClipboardFormatListener(Handle); }
        if (controlling) { controlling = false; Input.Capture(Handle, false); Cursor.Clip = Rectangle.Empty; Cursor.Show(); Cursor.Position = saved; }
        request?.TrySetResult(false); session?.Cancel(); lock (router) router.Release(); connection?.Dispose();
    }
    async Task Connect(string? notice = null)
    {
        if (editing || busy || session != null || !Register()) return;
        var local = Lan.List().FirstOrDefault();
        if (local == null) { status.Text = "No private network available."; return; }
        var chosen = nearby.SelectedItem as Device;
        if (!receiver && trusted == null && chosen == null) { status.Text = "Choose an Alt PC."; return; }
        screen = monitor.SelectedItem as MonitorProbe.ScreenInfo;
        // Use the configured return cable, even if Windows last saw Alt's input.
        // MonitorProbe always checks the live input before issuing a write.
        if (!receiver && setup?.Main is uint home && setup.Alt is uint away && home != away)
            screen = new MonitorProbe.ScreenInfo(setup.Model, home, [home, away]);
        else if (!receiver)
        {
            status.Text = "Select the Main input and rescan in Edit setup."; return;
        }
        dest = setup!.Alt!.Value;
        var savedPeer = trusted;
        session = new(); Ready(); string result = "Stopped. Reconnect when ready.";
        DisplaySession? display = null;
        Task? transition = null;
        bool retry = false;
        string? failure = null;
        string stage = "Network connection";
        using var approval = new CancellationTokenSource();
        using var countdown = new System.Windows.Forms.Timer { Interval = 1000 };
        try
        {
            var token = session.Token;
            TcpClient tcp;
            if (receiver)
            {
                status.Text = notice ?? (trusted == null ? "Waiting for a request. Only accept a code you see on your Main PC." : "Ready. Only your paired Main PC can switch here.");
                tcp = await Pairing.Accept(local, setup!.Name!, Pairing.Id(identity), token);
            }
            else
            {
                session.CancelAfter(12000);
                status.Text = "Finding your Alt PC…";
                if (savedPeer != null) chosen = (await Pairing.Search(local, token, savedPeer.Id)).FirstOrDefault();
                if (chosen == null || !local.Allows(chosen.Address)) throw new IOException("Alt PC is offline. Open C2K OneBridge there and retry.");
                tcp = new TcpClient(new IPEndPoint(local.Address, 0));
                try { await tcp.ConnectAsync(chosen.Address, Pairing.Port, token); } catch { tcp.Dispose(); throw; }
            }
            retry = receiver;
            session.CancelAfter(12000);
            using var link = new Link(tcp, savedPeer?.Id ?? (receiver ? null : chosen?.Id));
            stage = "Secure connection";
            await link.Authenticate(receiver, identity, token);
            stage = "Device verification";
            var remote = await link.Identify(receiver, setup!.Name!, savedPeer?.Id, token);
            if (!receiver && savedPeer == null && remote.Name != chosen?.Name) throw new IOException("Device name changed. Refresh nearby PCs.");
            stage = "Monitor check";
            if (!link.SupportsSetup && dest == 0) throw new IOException("Update Alt or select the Alt port manually.");
            if (!link.SupportsSetup) await link.CheckMonitor(setup.Model, dest, token);
            if (savedPeer == null)
            {
                stage = "Approval";
                session.CancelAfter(Timeout.Infinite);
                var remaining = TimeSpan.FromMinutes(5);
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                approval.CancelAfter(remaining);
                void Tick()
                {
                    var seconds = Math.Max(0, (int)Math.Ceiling((remaining - elapsed.Elapsed).TotalSeconds));
                    intro.Text = $"{seconds / 60}:{seconds % 60:00} remaining   /   {remote.Name}";
                }
                countdown.Tick += (_, _) => Tick();
                countdown.Start();
                digits.Text = remote.Digits.Insert(3, "   ");
                Ready();
                Tick();
                if (receiver)
                {
                    request = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    Ready();
                    Tick(); status.Text = "Accept only if both codes match. This grants keyboard and mouse access until you forget this PC.";
                    Reveal();
                    using var wait = CancellationTokenSource.CreateLinkedTokenSource(token, approval.Token);
                    if (!await request.Task.WaitAsync(wait.Token)) throw new IOException("Request declined.");
                }
                else
                {
                    status.Text = "Check this code on Alt, then click Accept there. Stop if different.";
                }
            }
            using var confirm = CancellationTokenSource.CreateLinkedTokenSource(token, approval.Token);
            await link.Confirm(true, confirm.Token);
            bool textAllowed = false;
            if (link.SupportsSetup)
            {
                using var check = CancellationTokenSource.CreateLinkedTokenSource(token);
                check.CancelAfter(6000);
                var options = await link.Exchange(LocalOptions(), check.Token);
                peerDisplays = options.Displays;
                textAllowed = setup.CopyText && options.Text;
                if (!receiver && dest == 0)
                {
                    var localDisplay = monitor.Items.Cast<MonitorProbe.ScreenInfo>().SingleOrDefault(m => m.Model == setup.Model);
                    if (localDisplay == null || options.Model != setup.Model || !localDisplay.Sources.Contains(options.Port) || options.Port == 0 || options.Port == setup.Main)
                        throw new IOException("Check the Alt cable in setup. " + MatchHint());
                    dest = options.Port;
                }
                try { await link.CheckMonitor(setup.Model, dest, check.Token); }
                catch (IOException) { throw new IOException("Check shared display and Alt port. " + MatchHint()); }
            }
            if (!receiver && setup.Alt == 0)
            {
                var mapped = setup with { Alt = dest };
                File.WriteAllText(Config + ".tmp", JsonSerializer.Serialize(mapped));
                File.Move(Config + ".tmp", Config, true);
                setup = mapped;
                source.SelectedItem = new Port(dest);
            }
            countdown.Stop();
            approval.CancelAfter(Timeout.Infinite);
            stage = "Session";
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
                await Switch(); if (!controlling) { result = status.Text; return; }
            }
            else { active = true; Ready(); status.Text = "Connected to " + remote.Name + ". Alt+X stops access."; }
            if (textAllowed) { WatchText(); if (!receiver && watching) CopyChanged(true); }
            var frame = new TextFrame();
            bool started = false;
            await Task.Run(() => link.Pump(msg =>
            {
                if (msg[0] is 6 or 7)
                {
                    if (!textAllowed || receiver && !started) throw new IOException("Text sharing is off.");
                    if (frame.Read(msg) is string text) BeginInvoke((Action)(() => PasteText(link, text)));
                    return;
                }
                if (!receiver) throw new IOException("Unexpected input.");
                if (msg[0] == 5 && !started)
                {
                    started = true;
                    if (!setup.NativeAlt)
                        Invoke((Action)(() => { if (!token.IsCancellationRequested) transition = CheckRefresh(setup.Model, token); }));
                    else
                    {
                        Invoke((Action)(() => { if (!token.IsCancellationRequested) transition = EnableNative(); }));
                        async Task EnableNative()
                        {
                            try
                            {
                                // HDMI handoff can temporarily remove the display from Windows.
                                for (int attempt = 0; ; attempt++)
                                {
                                    try { display = await Task.Run(() => new DisplaySession(setup.Model)); break; }
                                    catch (Exception) when (attempt < 12 && !token.IsCancellationRequested) { await Task.Delay(400, token); }
                                }
                                if (token.IsCancellationRequested) return;
                                await Task.Run(display.Start);
                                status.Text = "Sharing input   /   " + DisplaySession.State();
                            }
                            catch (Exception)
                            {
                                if (display != null) { await Task.Run(display.Dispose); display = null; }
                                status.Text = "Native mode unavailable. Sharing on the original desktop.";
                            }
                        }
                    }
                    return;
                }
                if (!started) throw new IOException("Input outside session.");
                lock (router) { token.ThrowIfCancellationRequested(); router.Apply(msg); }
            }, token, waitingForSwitch: receiver));
        }
        catch (Exception e)
        {
            if (!paused) result = session.IsCancellationRequested
                ? (stage == "Approval" || stage == "Session" ? "Session ended." : stage + " stopped or timed out. Retry on Main.")
                : approval.IsCancellationRequested ? "Approval expired after five minutes. Click Connect on Main to retry."
                : e is System.Security.Authentication.AuthenticationException && stage == "Secure connection" ? "Secure connection failed. Check device identity and refresh nearby PCs."
                : e is System.Security.Authentication.AuthenticationException && !e.Message.StartsWith("Pairing differs") ? stage + " failed. Check the paired device on both PCs."
                : e is EndOfStreamException ? stage + " ended on the other PC. Retry on Main."
                : e.Message;
            if (receiver && !paused && !session.IsCancellationRequested) failure = result;
        }
        finally
        {
            countdown.Stop(); digits.Text = ""; request = null;
            End();
            if (transition != null)
            {
                try { await transition; }
                catch { result = "Display transition failed."; }
                try { if (display != null) await Task.Run(display.Dispose); }
                catch { result = "Restore displays with Windows + P."; }
            }
            while (busy) await Task.Delay(50);
            if (active && !receiver && screen != null)
            {
                status.Text = "Restoring monitor input…";
                try { await Task.Run(() => MonitorProbe.Scan(screen.Model, dest, screen.Current)); }
                catch { result = "Could not restore via DDC. Use the monitor input button to select " + MonitorProbe.Label(screen.Current); }
            }
            bool wasSharing = active;
            active = false; connection = null; session.Dispose(); session = null;
            if (paused || editing) Unregister();
            Ready(); status.Text = result;
            if (active == false && !receiver && fromTray && result == "Session ended." && !closing) WindowState = FormWindowState.Minimized;
            fromTray = false;
            if (wasSharing && !closing && setup != null) _ = CheckAfterReturn(setup.Model);
            if (closing) Close();
            else if (editing) await Scan();
            else if (retry && !paused && !editing) { await Task.Delay(400); if (!IsDisposed && !paused && !editing && !closing && session == null) _ = Connect(failure); }
        }
    }
    async Task CheckAfterReturn(string model)
    {
        foreach (int delay in new[] { 900, 2000 })
        {
            await Task.Delay(delay);
            if (IsDisposed || closing || active || editing || busy || setup?.Model != model || (!receiver && session != null)) return;
            try { await Task.Run(() => DisplaySession.Boost(model)); }
            catch (Exception) { if (delay == 2000 && !IsDisposed && !active && !editing) status.Text = "Check the shared display refresh rate in Windows."; }
        }
    }
    async Task CheckRefresh(string model, CancellationToken token)
    {
        foreach (int delay in new[] { 550, 1500, 2500 })
        {
            try
            {
                await Task.Delay(delay, token);
                var reading = await Task.Run(() => DisplaySession.Boost(model), token);
                if (!token.IsCancellationRequested && receiver && active) status.Text = "Sharing input   /   " + reading;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { if (delay == 2500 && !token.IsCancellationRequested) status.Text = "Check the shared display refresh rate in Windows."; }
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
            Reveal(); if (Form.ActiveForm != this || !Input.Capture(Handle, true)) throw new IOException("Cannot capture input.");
            controlling = true; Ready(); saved = Cursor.Position;
            Cursor.Clip = new Rectangle(PointToScreen(new Point(8, 8)), new Size(1, 1)); Cursor.Hide();
            connection.Send(Input.Packet(5, 0, 0)); status.Text = "SHARING INPUT   /   Alt+X or Escape returns. Losing focus stops sharing.";
        }
        catch (Exception e) { status.Text = e.Message; End(); }
        finally { busy = false; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312 && registered) { if (session != null) { paused = receiver && !active; End(); } else if (!receiver && trusted != null) { fromTray = !Visible; Reveal(); _ = Connect(); } }
        if (m.Msg == 0x031D) CopyChanged();
        if (m.Msg == 0xff && controlling && m.WParam == IntPtr.Zero) router.Read(m.LParam, connection!.Send, End);
        base.WndProc(ref m);
    }
}
