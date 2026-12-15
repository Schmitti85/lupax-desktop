using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Lupax.Core;
using Microsoft.Win32;

namespace LupaxDesktop;

/// <summary>DPAPI (CurrentUser): nur dieses Windows-Konto auf diesem PC kann Passwort und Token entschlüsseln.</summary>
sealed class DpapiProtector : ISecretProtector
{
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LupaxDesktop.v1");
    public byte[] Protect(byte[] data) => ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
    public byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
}

/// <summary>„Mit Windows starten“ über HKCU\Software\Microsoft\Windows\CurrentVersion\Run.</summary>
static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "Lupax Desktop";

    static string Command => "\"" + (Environment.ProcessPath ?? Application.ExecutablePath) + "\" --autostart";

    public static bool IsEnabled
    {
        get
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(ValueName) is string; }
            catch { return false; }
        }
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey, true);
        if (on) k.SetValue(ValueName, Command, RegistryValueKind.String);
        else if (k.GetValue(ValueName) != null) k.DeleteValue(ValueName, false);
    }

    /// <summary>Wurde die EXE verschoben, den Autostart-Eintrag auf den neuen Pfad setzen.</summary>
    public static void FixPathIfNeeded()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k?.GetValue(ValueName) is string v && !string.Equals(v, Command, StringComparison.OrdinalIgnoreCase)) k.SetValue(ValueName, Command, RegistryValueKind.String);
        }
        catch { }
    }
}

static class Native
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();

    public const int WM_NCLBUTTONDOWN = 0xA1;
    public const int HTCAPTION = 2;

    /// <summary>Dunkle Titelleiste (Windows 10 20H1+ / 11), sonst ohne Wirkung.</summary>
    public static void SetDarkTitleBar(IntPtr hwnd, bool dark)
    {
        try { int v = dark ? 1 : 0; _ = DwmSetWindowAttribute(hwnd, 20, ref v, sizeof(int)); }
        catch { }
    }

    /// <summary>Windows 11: abgerundete Ecken und Rahmenfarbe. Unter Windows 10 ohne Wirkung.</summary>
    public static void RoundCorners(IntPtr hwnd, Color border)
    {
        try
        {
            int round = 2; // DWMWCP_ROUND
            _ = DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
            int c = border.R | (border.G << 8) | (border.B << 16); // COLORREF
            _ = DwmSetWindowAttribute(hwnd, 34, ref c, sizeof(int));
        }
        catch { }
    }
}

/// <summary>Farben wie im iOS-Widget, hell/dunkel nach Windows-Einstellung „App-Modus“.</summary>
sealed class Theme
{
    public bool Dark { get; private init; }
    public Color Bg, Text, Muted, Faint, In, Out, Warn, Break, Line, TodayBg, Go, Stop, BtnText, Hover;

    static Color H(string hex) => ColorTranslator.FromHtml(hex);

    public static bool SystemUsesDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static Theme Current() => SystemUsesDark() ? DarkTheme : LightTheme;

    /// <summary>Theme zur gewählten Darstellung ("system", "light", "dark").</summary>
    public static Theme For(string? mode) => mode switch
    {
        ThemeModes.Light => LightTheme,
        ThemeModes.Dark => DarkTheme,
        _ => Current(),
    };

    /// <summary>Farben für Eingabefelder und Schaltflächen in Dialogen.</summary>
    public Color InputBg => Dark ? ColorTranslator.FromHtml("#1e293b") : SystemColors.Window;
    public Color ErrorText => Dark ? ColorTranslator.FromHtml("#f87171") : Color.FromArgb(185, 28, 28);

    public static readonly Theme LightTheme = new()
    {
        Dark = false,
        Bg = H("#ffffff"), Text = H("#0f172a"), Muted = H("#64748b"), Faint = H("#94a3b8"),
        In = H("#0f766e"), Out = H("#64748b"), Warn = H("#b45309"), Break = H("#a16207"),
        Line = H("#e2e8f0"), TodayBg = H("#ccfbf1"), Go = H("#16a34a"), Stop = H("#dc2626"), BtnText = Color.White, Hover = H("#f1f5f9"),
    };

    public static readonly Theme DarkTheme = new()
    {
        Dark = true,
        Bg = H("#0f172a"), Text = H("#f1f5f9"), Muted = H("#94a3b8"), Faint = H("#64748b"),
        In = H("#2dd4bf"), Out = H("#94a3b8"), Warn = H("#fbbf24"), Break = H("#facc15"),
        Line = H("#334155"), TodayBg = H("#134e4a"), Go = H("#16a34a"), Stop = H("#ef4444"), BtnText = Color.White, Hover = H("#1e293b"),
    };
}

/// <summary>Darstellungs-Modi (in settings.json gespeichert).</summary>
static class ThemeModes
{
    public const string System = "system";
    public const string Light = "light";
    public const string Dark = "dark";

    public static string Normalize(string? m) => m == Light || m == Dark ? m : System;

    /// <summary>Reihenfolge des Umschalters im Fenster: Hell → Dunkel → System → Hell.</summary>
    public static string Next(string? m) => Normalize(m) switch { Light => Dark, Dark => System, _ => Light };

    public static string Name(string? m) => Normalize(m) switch { Light => "Hell", Dark => "Dunkel", _ => "System" };
}

/// <summary>Dialoge und Kontextmenü in der gewählten Darstellung einfärben.</summary>
static class ThemeApply
{
    public static void Dialog(Form f, Theme th)
    {
        f.BackColor = th.Bg;
        f.ForeColor = th.Text;
        if (f.IsHandleCreated) Native.SetDarkTitleBar(f.Handle, th.Dark);
        else f.HandleCreated += (_, _) => Native.SetDarkTitleBar(f.Handle, th.Dark);
        Controls(f.Controls, th);
    }

    static void Controls(Control.ControlCollection cs, Theme th)
    {
        foreach (Control c in cs)
        {
            switch (c)
            {
                case TextBox tb:
                    tb.BackColor = th.InputBg; tb.ForeColor = th.Text; tb.BorderStyle = BorderStyle.FixedSingle; break;
                case NumericUpDown nu:
                    nu.BackColor = th.InputBg; nu.ForeColor = th.Text; nu.BorderStyle = BorderStyle.FixedSingle; break;
                case ListBox lb:
                    lb.BackColor = th.InputBg; lb.ForeColor = th.Text; lb.BorderStyle = BorderStyle.FixedSingle; break;
                case Button b:
                    if (th.Dark)
                    {
                        b.FlatStyle = FlatStyle.Flat;
                        b.BackColor = th.InputBg;
                        b.ForeColor = th.Text;
                        b.FlatAppearance.BorderColor = th.Line;
                        b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(th.InputBg, 0.3f);
                        b.UseVisualStyleBackColor = false;
                    }
                    else { b.FlatStyle = FlatStyle.Standard; b.UseVisualStyleBackColor = true; b.ForeColor = SystemColors.ControlText; }
                    break;
                case Label l:
                    l.BackColor = Color.Transparent;
                    l.ForeColor = (l.Tag as string) switch { "muted" => th.Muted, "error" => th.ErrorText, _ => th.Text };
                    break;
                default:
                    c.BackColor = th.Bg; c.ForeColor = th.Text; break;
            }
            if (c.HasChildren) Controls(c.Controls, th);
        }
    }

    public static void Menu(ContextMenuStrip menu, Theme th)
    {
        menu.Renderer = new MenuRenderer(th);
        menu.BackColor = th.Dark ? ColorTranslator.FromHtml("#1e293b") : SystemColors.Menu;
        void Items(ToolStripItemCollection items)
        {
            foreach (ToolStripItem i in items)
            {
                i.ForeColor = th.Dark ? th.Text : SystemColors.MenuText;
                if (i is ToolStripMenuItem mi && mi.HasDropDownItems)
                {
                    mi.DropDown.BackColor = menu.BackColor;
                    Items(mi.DropDownItems);
                }
            }
        }
        Items(menu.Items);
    }
}

/// <summary>Menü-Renderer: hell = Windows-Standard, dunkel = eigene Farben. Auswahlpunkte (Tag "radio") als ●.</summary>
sealed class MenuRenderer : ToolStripProfessionalRenderer
{
    readonly Theme _th;
    public MenuRenderer(Theme th) : base(th.Dark ? new DarkColors() : new ProfessionalColorTable()) { _th = th; RoundedEdges = false; }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (_th.Dark) e.TextColor = e.Item.Enabled ? _th.Text : _th.Faint;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if (_th.Dark) e.ArrowColor = _th.Text;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        bool radio = (e.Item.Tag as string) == "radio";
        if (!_th.Dark && !radio) { base.OnRenderItemCheck(e); return; }
        var r = e.ImageRectangle;
        if (r.Width <= 0) r = new Rectangle(4, (e.Item.Height - 16) / 2, 16, 16);
        var color = _th.Dark ? _th.Text : SystemColors.MenuText;
        TextRenderer.DrawText(e.Graphics, radio ? "●" : "✓", e.Item.Font, r, color,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    sealed class DarkColors : ProfessionalColorTable
    {
        static readonly Color Bg = ColorTranslator.FromHtml("#1e293b");
        static readonly Color Sel = ColorTranslator.FromHtml("#334155");
        static readonly Color Border = ColorTranslator.FromHtml("#475569");
        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Sel;
        public override Color MenuItemSelected => Sel;
        public override Color MenuItemSelectedGradientBegin => Sel;
        public override Color MenuItemSelectedGradientEnd => Sel;
        public override Color MenuItemPressedGradientBegin => Sel;
        public override Color MenuItemPressedGradientEnd => Sel;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Bg;
        public override Color CheckBackground => Bg;
        public override Color CheckSelectedBackground => Sel;
        public override Color CheckPressedBackground => Sel;
    }
}

/// <summary>Tray-Symbole zur Laufzeit gezeichnet: grün = eingestempelt, orange = Pause, grau = nicht eingestempelt / offline.</summary>
static class TrayIcons
{
    public static Icon Make(Color fill, bool hollow)
    {
        int n = Math.Max(16, SystemInformation.SmallIconSize.Width);
        if (n < 32) n = 32; // Windows skaliert sauber herunter
        using var bmp = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            float pad = n * 0.04f;
            var r = new RectangleF(pad, pad, n - 2 * pad, n - 2 * pad);
            Color textColor = Color.White;
            if (hollow)
            {
                using var pen = new Pen(fill, n * 0.11f);
                var ri = RectangleF.Inflate(r, -n * 0.055f, -n * 0.055f);
                g.DrawEllipse(pen, ri);
                textColor = fill;
            }
            else
            {
                using var b = new SolidBrush(fill);
                g.FillEllipse(b, r);
            }
            using var f = new Font("Segoe UI", n * 0.56f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var tb = new SolidBrush(textColor);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("L", f, tb, new RectangleF(0, n * 0.02f, n, n), sf);
        }
        IntPtr h = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(h);
            return (Icon)tmp.Clone();
        }
        finally { Native.DestroyIcon(h); }
    }
}
