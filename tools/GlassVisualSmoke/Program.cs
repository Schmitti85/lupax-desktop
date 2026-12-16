using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Lupax.Core;

// Visueller Smoke-Test für Acrylic-Glas (Windows). Schreibt PNGs nach --out=...
// Hinweis: CopyFromScreen erfasst DWM-Blur oft nicht korrekt (schwarz/flach) –
// die PNGs zeigen trotzdem, ob der Client schwarz/transparent vs. grau-opak ist.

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
        var policy = new AccentPolicy { AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND, AccentFlags = 0, GradientColor = abgr };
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

        // Bunte „Desktop“-Fläche dahinter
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

        foreach (var (intensity, dark) in new[] { (0, false), (50, false), (100, false), (100, true) })
        {
            using var glass = new GlassPane(intensity, dark);
            glass.StartPosition = FormStartPosition.Manual;
            glass.Location = new Point(wallpaper.Left + 160, wallpaper.Top + 90);
            glass.Show();
            glass.Refresh();
            Application.DoEvents();
            Thread.Sleep(400);
            Capture(glass, Path.Combine(outDir, $"glass-i{intensity}-{(dark ? "dark" : "light")}.png"));
            glass.Close();
        }

        wallpaper.Close();
        File.WriteAllText(Path.Combine(outDir, "README.txt"),
            "Glass visual smoke. If DWM blur captured correctly you should see the colourful backdrop through intensity 50/100.\n" +
            "Many CI/RDP captures show black instead of blur — still useful to confirm no solid grey wash at high intensity.\n");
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

    public GlassPane(int intensity, bool dark)
    {
        _intensity = intensity;
        _dark = dark;
        Text = "Glass " + intensity;
        FormBorderStyle = FormBorderStyle.None;
        Size = new Size(360, 260);
        TopMost = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        bool glass = GlassEffect.IsEnabled(intensity);
        if (glass)
        {
            BackColor = Color.Black;
            DoubleBuffered = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool glass = GlassEffect.IsEnabled(_intensity);
        if (glass)
        {
            g.Clear(Color.Black); // kein Wash
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }
        else g.Clear(BackColor);

        var card = glass
            ? (_dark ? Color.FromArgb(55, 65, 85) : Color.FromArgb(255, 255, 255))
            : (_dark ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249));
        using (var b = new SolidBrush(card))
        using (var path = Round(new Rectangle(16, 70, Width - 32, 100), 12))
            g.FillPath(b, path);

        using var font = new Font("Segoe UI Semibold", 14f);
        using var br = new SolidBrush(_dark ? Color.White : Color.FromArgb(15, 23, 42));
        string label = $"Glas {GlassEffect.PercentLabel(_intensity)} · {(_dark ? "Dunkel" : "Hell")}";
        if (glass)
            g.DrawString(label, font, br, new RectangleF(16, 20, Width - 32, 40),
                new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        else
            TextRenderer.DrawText(g, label, font, new Rectangle(16, 20, Width - 32, 40), br.Color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        using var small = new Font("Segoe UI", 10f);
        g.DrawString(glass ? "Blur should show colourful backdrop" : "Opaque (intensity 0)", small,
            _dark ? Brushes.LightGray : Brushes.DimGray, new PointF(28, 110));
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
