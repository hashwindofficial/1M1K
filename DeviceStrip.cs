using System.Drawing.Drawing2D;

sealed class MatrixHeading : Control
{
    // Five columns per glyph, low bit at the top.
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789?";
    static readonly string[] Shapes = ("7E1111117E 7F49494936 3E41414122 7F4141221C 7F49494941 7F09090901 3E4149497A 7F0808087F 00417F4100 2040413F01 7F08142241 7F40404040 7F020C027F 7F0408107F 3E4141413E 7F09090906 3E4151215E 7F09192946 4649494931 01017F0101 3F4040403F 1F2040201F 7F2018207F 6314081463 0304780403 6151494543 3E5149453E 00427F4000 4261514946 2141454B31 1814127F10 2745454539 3C4A494930 0171090503 3649494936 064949291E 0201510906").Split(' ');
    public MatrixHeading() { DoubleBuffered = true; AccessibleRole = AccessibleRole.StaticText; }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); AccessibleName = Text; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        float pitch = Math.Min(Height / 9f, Width / (6f * Math.Max(Text.Length, 1)));
        float x = 1, top = (Height - 7 * pitch) / 2;
        foreach (char ch in Text.ToUpperInvariant())
        {
            int index = Alphabet.IndexOf(ch);
            if (ch is '.' or '-') g.FillRectangle(Brushes.White, x, top + (ch == '.' ? 6 : 3) * pitch, pitch * (ch == '.' ? 1 : 4), pitch);
            else if (index < 0 && ch != ' ') index = Alphabet.Length - 1;
            if (index >= 0) for (int c = 0; c < 5; c++)
            {
                int mask = Convert.ToByte(Shapes[index].Substring(c * 2, 2), 16);
                for (int r = 0; r < 7; r++) if ((mask & (1 << r)) != 0)
                    g.FillEllipse(Brushes.White, x + c * pitch, top + r * pitch, pitch * .79f, pitch * .79f);
            }
            x += pitch * 6;
        }
    }
}

sealed class DeviceStrip : Control
{
    readonly Dictionary<string, Bitmap> assets = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 16 };
    string shared = "", other = "", owner = "";
    long start;
    float offset;
    public DeviceStrip()
    {
        DoubleBuffered = true;
        foreach (string name in new[] { "Zowie", "BenQ", "ViewSonic", "Mouse", "Wooting" })
        {
            using var file = typeof(DeviceStrip).Assembly.GetManifestResourceStream(name + ".png");
            using var raw = new Bitmap(file!);
            assets[name] = new Bitmap(raw);
        }
        timer.Tick += (_, _) =>
        {
            float p = Math.Min(1, (Environment.TickCount64 - start) / 230f);
            offset = 10 * (1 - p) * (1 - p);
            if (p >= 1 || !Visible) { offset = 0; timer.Stop(); }
            Invalidate();
        };
    }
    static string Brand(string model) => model.ToUpperInvariant() switch
    {
        var x when x.StartsWith("XL") => "Zowie",
        var x when x.StartsWith("EX") => "BenQ",
        var x when x.StartsWith("XG") => "ViewSonic",
        _ => ""
    };
    public void SetDevices(string display, string local, string input)
    {
        if ((display, local, input) == (shared, other, owner)) return;
        (shared, other, owner) = (display, local, input);
        AccessibleName = $"Shared display {shared}. Local display {other}. Input {owner}.";
        if (Visible && SystemInformation.IsMenuAnimationEnabled) { start = Environment.TickCount64; offset = 10; timer.Start(); }
        Invalidate();
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { timer.Dispose(); foreach (var image in assets.Values) image.Dispose(); }
        base.Dispose(disposing);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.ScaleTransform(Width / 432f, Height / 148f);
        using var dark = new SolidBrush(Color.FromArgb(25, 25, 25));
        using var border = new Pen(Color.FromArgb(62, 62, 62));
        using var title = new Font("Consolas", 13, GraphicsUnit.Pixel);
        using var small = new Font("Consolas", 11, GraphicsUnit.Pixel);
        using var layout = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        void Card(int x, int w, string label, string name)
        {
            var rect = new RectangleF(x + 1, 1, w - 2, 145);
            g.FillRoundedRectangle(dark, rect, new SizeF(13, 13)); g.DrawRoundedRectangle(border, rect, new SizeF(13, 13));
            g.DrawString(label, small, Brushes.Silver, new RectangleF(x, 10, w, 18), layout);
            g.DrawString(name, title, Brushes.White, new RectangleF(x + 3, 116, w - 6, 24), layout);
        }
        void Screen(int x, int w, string name)
        {
            var brand = Brand(name);
            if (assets.TryGetValue(brand, out var bmp)) g.DrawImage(bmp, x + (w - 106) / 2, 16 + offset, 106, 106);
            else { g.DrawRoundedRectangle(Pens.Gray, new RectangleF(x + w / 2 - 36, 41 + offset, 72, 44), new SizeF(5, 5)); g.DrawLine(Pens.Gray, x + w / 2, 85 + offset, x + w / 2, 96 + offset); g.DrawLine(Pens.Gray, x + w / 2 - 16, 96 + offset, x + w / 2 + 16, 96 + offset); }
        }
        var width = other.Length > 0 ? 138 : 211;
        Card(0, width, "SHARED", shared); Screen(0, width, shared);
        if (other.Length > 0) { Card(147, 138, "STAYS HERE", other); Screen(147, 138, other); }
        int right = 432 - width;
        Card(right, width, "INPUT", owner);
        g.DrawImage(assets["Wooting"], right + width / 2 - 65, 18 + offset, 98, 98);
        g.DrawImage(assets["Mouse"], right + width / 2 + 19, 44 + offset, 50, 50);
    }
}
