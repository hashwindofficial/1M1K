using System.Runtime.InteropServices;
using System.Text;

sealed class CableLine : Control
{
    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    long stamp;
    public string Main = "Main", Alt = "Alt";
    public CableLine()
    {
        DoubleBuffered = true;
        timer.Tick += (_, _) => { if (!Visible || Environment.TickCount64 - stamp >= 260) timer.Stop(); Invalidate(); };
    }
    public void Pulse()
    {
        if (Visible && SystemInformation.IsMenuAnimationEnabled) { stamp = Environment.TickCount64; timer.Start(); }
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        float k = Width / 432f; g.ScaleTransform(k, k);
        using var pen = new Pen(Color.Gray, 1.5f);
        g.DrawRectangle(pen, 204, 5, 24, 15); g.DrawLine(pen, 216, 20, 216, 24); g.DrawLine(pen, 209, 24, 223, 24);
        float p = timer.Enabled ? Math.Clamp((Environment.TickCount64 - stamp) / 260f, 0, 1) : 1;
        using var f = new Font("Consolas", 12, GraphicsUnit.Pixel);
        foreach (int side in new[] { -1, 1 })
        {
            float x = 216 + side * 90;
            g.DrawString(side < 0 ? Main : Alt, f, Brushes.Silver, side < 0 ? 4 : 316, 5);
            g.DrawLine(pen, x, 13, x - side * 70, 13);
            g.FillEllipse(Brushes.WhiteSmoke, x - side * 70 * p - 3, 10, 6, 6);
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
}

sealed class TextFrame
{
    byte[]? data;
    int offset;
    public string? Read(byte[] msg)
    {
        if (msg[0] == 6)
        {
            int n = BitConverter.ToInt32(msg, 1);
            if (data != null || n is < 1 or > 8192) throw new IOException("Invalid text length.");
            data = new byte[n]; offset = 0; return null;
        }
        if (msg[0] != 7 || data == null) throw new IOException("Unexpected text.");
        int take = Math.Min(8, data.Length - offset);
        Array.Copy(msg, 1, data, offset, take); offset += take;
        if (offset < data.Length) return null;
        var text = new UTF8Encoding(false, true).GetString(data);
        data = null;
        return text.Contains('\0') ? null : text;
    }
}

partial class MainWindow
{
    readonly CableLine wire = new();
    readonly MonoToggle copyText = new() { Text = "Sync text clipboard" };
    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    bool watching;
    uint seen;
    void WatchText()
    {
        seen = GetClipboardSequenceNumber();
        watching = AddClipboardFormatListener(Handle);
    }
    void CopyChanged(bool initial = false)
    {
        if (!watching || !active || connection == null || (!initial && GetClipboardSequenceNumber() == seen)) return;
        seen = GetClipboardSequenceNumber();
        try
        {
            var data = Clipboard.GetDataObject();
            if (data == null || data.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing") || data.GetDataPresent("CanIncludeInClipboardHistory") || data.GetDataPresent("CanUploadToCloudClipboard")) return;
            if (data.GetData(DataFormats.UnicodeText, false) is string value) connection.SendText(value);
        }
        catch (ExternalException) { }
    }
    void PasteText(Link sender, string text)
    {
        if (!active || !watching || connection != sender || text.Length == 0) return;
        try { Clipboard.SetDataObject(text, true, 1, 5); seen = GetClipboardSequenceNumber(); }
        catch (ExternalException) { status.Text = "Clipboard busy. Copy the text again."; }
    }
    Dictionary<string, int>? peerDisplays;
    Link.Options LocalOptions()
    {
        var models = monitor.Items.Cast<MonitorProbe.ScreenInfo>().GroupBy(m => m.Model.ToUpperInvariant()).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => DisplaySession.Cable(g.First().Model));
        return new(models, setup!.CopyText, setup.Model, (receiver ? setup.Alt : setup.Main) ?? 0);
    }
    static bool Fits(uint id, int cable) => cable == 15 ? id is 15 or 16 : cable == 17 && id is 17 or 18 or 19;
    void Guide()
    {
        if (monitor.SelectedItem is not MonitorProbe.ScreenInfo m) return;
        int here = DisplaySession.Cable(m.Model), there = peerDisplays?.GetValueOrDefault(m.Model.ToUpperInvariant()) ?? 0;
        void Suggest(ComboBox box, int kind, bool local)
        {
            if (box.SelectedIndex >= 0) return;
            var ports = m.Sources.Where(id => Fits(id, kind)).ToArray();
            if (ports.Length == 1) box.SelectedItem = new Port(ports[0]);
            else if (local && Fits(m.Current, kind) && kind != there) box.SelectedItem = new Port(m.Current);
        }
        Suggest(receiver ? source : mainPort, here, true); Suggest(receiver ? mainPort : source, there, false);
        string Label(int n) => n == 15 ? "DisplayPort" : n == 17 ? "HDMI" : "Confirm port";
        wire.Main = mainPort.SelectedItem?.ToString() ?? Label(receiver ? there : here); wire.Alt = source.SelectedItem?.ToString() ?? Label(receiver ? here : there); wire.Pulse();
    }
    string MatchHint()
    {
        if (peerDisplays == null) return "Confirm ports. Only the active socket is reported.";
        var matches = monitor.Items.Cast<MonitorProbe.ScreenInfo>().Where(m => peerDisplays.ContainsKey(m.Model.ToUpperInvariant())).Select(m => m.Model).ToArray();
        return matches.Length == 0 ? "No common model found. Rescan on both PCs." : "Seen on both PCs: " + string.Join(", ", matches) + ". Confirm the socket numbers.";
    }
}

sealed class MonoToggle : CheckBox
{
    public MonoToggle() { Cursor = Cursors.Hand; DoubleBuffered = true; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? Color.Black);
        float k = DeviceDpi / 96f;
        g.ScaleTransform(k, k);
        float y = Height / k / 2 - 8;
        g.FillRoundedRectangle(Checked ? Brushes.WhiteSmoke : Brushes.DimGray, new RectangleF(0, y, 30, 16), new SizeF(8, 8));
        g.FillEllipse(Checked ? Brushes.Black : Brushes.WhiteSmoke, Checked ? 16 : 2, y + 2, 12, 12);
        g.ResetTransform();
        var r = ClientRectangle; r.X = (int)(39 * k); r.Width -= r.X;
        TextRenderer.DrawText(g, Text, Font, r, Enabled ? Color.WhiteSmoke : Color.Silver, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, r, ForeColor, BackColor);
    }
}
sealed class MonoList : ComboBox
{
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 15 || !IsHandleCreated) return;
        using var g = CreateGraphics();
        int x = Width - 16 * DeviceDpi / 96, y = Height / 2;
        using var fill = new SolidBrush(BackColor);
        g.FillRectangle(fill, x - 11, 0, Width - x + 11, Height);
        using var edge = new Pen(Focused ? Color.White : Color.FromArgb(65, 65, 65));
        g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        g.DrawLines(Pens.WhiteSmoke, new Point[] { new(x - 4, y - 2), new(x, y + 2), new(x + 4, y - 2) });
    }
}
