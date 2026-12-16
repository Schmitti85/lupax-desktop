using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Lupax.Core;

// Visueller Smoke-Test für Acrylic-Glas (Windows). Schreibt PNGs nach --out=...
// Hinweis: CopyFromScreen erfasst DWM-Blur oft nicht korrekt (schwarz/flach) –
// die PNGs zeigen trotzdem, ob der Client schwarz/transparent vs. grau-opak ist,
// und ob GDI+-Text (Kommen, Platzhalterzeit) einzeilig ohne En-Dash-Artefakte ist.

static class Native
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);
    [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMSBT_TRANSIENTWINDOW = 3;
    const int WCA_ACCENT_POLICY = 19;
    const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    [StructLayout(LayoutKind.Sequential)] struct Margins { public int Left, Right, Top, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct AccentPolicy { public int AccentState, AccentFlags, GradientColor, AnimationId; }
    [StructLayout(LayoutKind.Sequential)] struct WindowCompositionAttributeData { public int Attribute; public IntPtr Data; public int SizeOfData; }

    public static void EnableAcrylic(IntPtr hwnd, Color tint, byte alpha)
    {
        try
        {
            int acrylic = DWMSBT_TRANSIENTWINDOW;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref acrylic, sizeof(int));
        }
        catch { }
        try
        {
            var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref m);
        }
        catch { }
        int abgr = (alpha << 24) | (tint.B << 16) | (tint.G << 8) | tint.R;
        var policy = new AccentPolicy { AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND, AccentFlags = 2, GradientColor = abgr };
        int size = Marshal.SizeOf<AccentPolicy>();
        IntPtr p = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, p, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = p, SizeOfData = size };
            _ = SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(p); }
    }
}

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        string outDir = args.Select(a => a.StartsWith("--out=") ? a[6..] : null).FirstOrDefault(x => x != null)
            ?? Path.Combine(Path.GetTempPath(), "lupax-glass-smoke");
        Directory.CreateDirectory(outDir);

        ApplicationConfiguration.Initialize();

        var wallpaper = new Form
        {
            Text = "Wallpaper",
            FormBorderStyle = FormBorderStyle.None,
            Bounds = new Rectangle(80, 80, 720, 480),
            StartPosition = FormStartPosition.Manual,
            TopMost = false,
        };
        wallpaper.Paint += (_, e) =>
        {
            using var lg = new LinearGradientBrush(wallpaper.ClientRectangle, Color.FromArgb(255, 40, 120, 220), Color.FromArgb(255, 240, 90, 40), 35f);
            e.Graphics.FillRectangle(lg, wallpaper.ClientRectangle);
            using var f = new Font("Segoe UI", 28, FontStyle.Bold);
            e.Graphics.DrawString("COLOURFUL BACKDROP", f, Brushes.White, 40, 180);
            e.Graphics.DrawString("circles · stripes · text", f, Brushes.Yellow, 40, 230);
            for (int i = 0; i < 8; i++)
            {
                using var b = new SolidBrush(Color.FromArgb(200, (i * 40) % 255, 255 - i * 20, i * 30));
                e.Graphics.FillEllipse(b, 80 + i * 70, 60, 50, 50);
            }
        };
        wallpaper.Show();
        wallpaper.Refresh();

        foreach (var (intensity, dark) in new[]
        {
            (0, false), (50, false), (100, false),
            (0, true), (50, true), (100, true),
        })
        {
            using var glass = new GlassPane(intensity, dark);
            glass.StartPosition = FormStartPosition.Manual;
            glass.Location = new Point(wallpaper.Left + 160, wallpaper.Top + 90);
            glass.Show();
            glass.Refresh();
            Application.DoEvents();
            Thread.Sleep(450);
            Capture(glass, Path.Combine(outDir, $"glass-i{intensity}-{(dark ? "dark" : "light")}.png"));
            glass.Close();
        }

        wallpaper.Close();
        File.WriteAllText(Path.Combine(outDir, "README.txt"),
            "Glass visual smoke (0/50/100 × light/dark).\n" +
            "Expect: colourful backdrop visible through intensity 50/100 if DWM capture works;\n" +
            "CI often shows black/flat instead of blur. Confirm no solid grey wash and\n" +
            "that '▶ Kommen' is one line and placeholder '-:--:--' is clean ASCII.\n");
        Environment.Exit(0);
    }

    static void Capture(Form f, string path)
    {
        var r = f.RectangleToScreen(f.ClientRectangle);
        using var bmp = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.Location, Point.Empty, r.Size);
        bmp.Save(path, ImageFormat.Png);
    }
}

sealed class GlassPane : Form
{
    readonly int _intensity;
    readonly bool _dark;
    Bitmap? _buf;

    public GlassPane(int intensity, bool dark)
    {
        _intensity = intensity;
        _dark = dark;
        Text = "Glass " + intensity;
        FormBorderStyle = FormBorderStyle.None;
        Size = new Size(360, 280);
        TopMost = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        bool glass = GlassEffect.IsEnabled(intensity);
        if (glass)
        {
            BackColor = Color.Black;
            DoubleBuffered = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
            SetStyle(ControlStyles.Opaque, true);
        }
        else
        {
            BackColor = dark ? Color.FromArgb(15, 23, 42) : Color.White;
            DoubleBuffered = true;
        }
        HandleCreated += (_, _) =>
        {
            if (!glass) return;
            var tint = dark ? Color.FromArgb(20, 24, 36) : Color.FromArgb(255, 255, 255);
            Native.EnableAcrylic(Handle, tint, GlassEffect.AcrylicTintAlpha(intensity));
        };
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (GlassEffect.IsEnabled(_intensity)) return;
        base.OnPaintBackground(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0014 && GlassEffect.IsEnabled(_intensity)) { m.Result = (IntPtr)1; return; }
        base.WndProc(ref m);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        bool glass = GlassEffect.IsEnabled(_intensity);
        if (glass)
        {
            if (_buf == null || _buf.Size != ClientSize)
            {
                _buf?.Dispose();
                _buf = new Bitmap(Math.Max(1, Width), Math.Max(1, Height), PixelFormat.Format32bppPArgb);
            }
            using (var g = Graphics.FromImage(_buf))
            {
                g.Clear(Color.Black);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                PaintContent(g, glass: true);
            }
            e.Graphics.CompositingMode = CompositingMode.SourceCopy;
            e.Graphics.DrawImageUnscaled(_buf, 0, 0);
            return;
        }

        var g2 = e.Graphics;
        g2.Clear(BackColor);
        g2.SmoothingMode = SmoothingMode.AntiAlias;
        PaintContent(g2, glass: false);
    }

    void PaintContent(Graphics g, bool glass)
    {
        var card = glass
            ? (_dark ? Color.FromArgb(55, 65, 85) : Color.FromArgb(255, 255, 255))
            : (_dark ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249));
        using (var b = new SolidBrush(card))
        using (var path = Round(new Rectangle(16, 56, Width - 32, 88), 12))
            g.FillPath(b, path);

        // Großer grüner Kommen-Button – GDI+ NoWrap wie in MiniWindow
        var btn = new Rectangle(16, 160, Width - 32, 48);
        using (var b = new SolidBrush(Color.FromArgb(22, 163, 74)))
        using (var path = Round(btn, 12))
            g.FillPath(b, path);

        using var btnFont = new Font("Segoe UI Semibold", 17f, FontStyle.Regular, GraphicsUnit.Pixel);
        using var sf = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces,
        };
        string glyph = "▶", label = "Kommen";
        float gw = g.MeasureString(glyph, btnFont, PointF.Empty, sf).Width;
        float tw = g.MeasureString(label, btnFont, PointF.Empty, sf).Width;
        float gap = 5f;
        float total = gw + gap + tw;
        float x = btn.X + Math.Max(0, (btn.Width - total) / 2f);
        using var white = new SolidBrush(Color.White);
        if (glass)
        {
            g.DrawString(glyph, btnFont, white, new RectangleF(x, btn.Y, gw + 2, btn.Height),
                new StringFormat(sf) { Alignment = StringAlignment.Center });
            g.DrawString(label, btnFont, white, new RectangleF(x + gw + gap, btn.Y, btn.Right - (x + gw + gap), btn.Height), sf);
        }
        else
        {
            TextRenderer.DrawText(g, glyph + "  " + label, btnFont, btn, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        using var clockFont = new Font("Segoe UI Semibold", 34f, FontStyle.Regular, GraphicsUnit.Pixel);
        string clock = "-:--:--";
        var clockR = new Rectangle(16, 8, Width - 32, 44);
        if (glass)
        {
            using var faint = new SolidBrush(_dark ? Color.FromArgb(148, 163, 184) : Color.FromArgb(148, 163, 184));
            using var csf = new StringFormat(StringFormat.GenericTypographic)
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap,
            };
            g.DrawString(clock, clockFont, faint, clockR, csf);
        }
        else
        {
            TextRenderer.DrawText(g, clock, clockFont, clockR, Color.Gray,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        using var font = new Font("Segoe UI Semibold", 12f);
        using var br = new SolidBrush(_dark ? Color.White : Color.FromArgb(15, 23, 42));
        string label2 = $"Glas {GlassEffect.PercentLabel(_intensity)} · {(_dark ? "Dunkel" : "Hell")}";
        if (glass)
            g.DrawString(label2, font, br, new RectangleF(24, 70, Width - 48, 28),
                new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap });
        else
            TextRenderer.DrawText(g, label2, font, new Rectangle(24, 70, Width - 48, 28), br.Color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        using var small = new Font("Segoe UI", 9.5f);
        g.DrawString(glass ? "Blur should show colourful backdrop" : "Opaque (intensity 0)", small,
            _dark ? Brushes.LightGray : Brushes.DimGray, new PointF(28, 104));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _buf?.Dispose();
        base.Dispose(disposing);
    }

    static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
