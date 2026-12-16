using System.Drawing.Drawing2D;
using System.Drawing.Text;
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
    [DllImport("dwmapi.dll")] static extern int DwmGetColorizationColor(out uint pcrColorization, out bool pfOpaqueBlend);
    [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins pMarInset);
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SystemParametersInfo(int uiAction, int uiParam, ref int pvParam, int fWinIni);
    [DllImport("user32.dll")]
    static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    public const int WM_NCLBUTTONDOWN = 0xA1;
    public const int HTCAPTION = 2;
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    const int DWMWA_BORDER_COLOR = 34;
    const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int DWMWCP_ROUND = 2;
    const int DWMSBT_NONE = 1;
    const int DWMSBT_TRANSIENTWINDOW = 3; // Acrylic (Win11 22H2+)
    const int SPI_GETCLIENTAREAANIMATION = 0x1042;
    const int WCA_ACCENT_POLICY = 19;
    const int ACCENT_DISABLED = 0;
    const int ACCENT_ENABLE_BLURBEHIND = 3;
    const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    [StructLayout(LayoutKind.Sequential)]
    struct Margins { public int Left, Right, Top, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor; // ABGR
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    /// <summary>Dunkle Titelleiste (Windows 10 20H1+ / 11), sonst ohne Wirkung.</summary>
    public static void SetDarkTitleBar(IntPtr hwnd, bool dark)
    {
        try { int v = dark ? 1 : 0; _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, sizeof(int)); }
        catch { }
    }

    /// <summary>Windows 11: abgerundete Ecken, Rahmenfarbe und immersive Dark Mode. Unter Windows 10 ohne / mit Teilwirkung.</summary>
    public static void RoundCorners(IntPtr hwnd, bool dark, Color border)
    {
        try
        {
            int darkMode = dark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));
            int round = DWMWCP_ROUND;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            int c = border.R | (border.G << 8) | (border.B << 16); // COLORREF
            _ = DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref c, sizeof(int));
        }
        catch { }
    }

    /// <summary>Windows 11: abgerundete Ecken und Rahmenfarbe (Dark Mode nach System).</summary>
    public static void RoundCorners(IntPtr hwnd, Color border) => RoundCorners(hwnd, Theme.SystemUsesDark(), border);

    /// <summary>Windows-Akzentfarbe (DWM Colorization bzw. Registry AccentColor).</summary>
    public static Color GetAccentColor()
    {
        try
        {
            if (DwmGetColorizationColor(out uint c, out _) == 0)
            {
                // 0xAARRGGBB
                int r = (int)((c >> 16) & 0xFF);
                int g = (int)((c >> 8) & 0xFF);
                int b = (int)(c & 0xFF);
                if (r + g + b > 40) return Color.FromArgb(r, g, b);
            }
        }
        catch { }
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (k?.GetValue("AccentColor") is int v)
            {
                // COLORREF BGR
                int r = v & 0xFF, g = (v >> 8) & 0xFF, b = (v >> 16) & 0xFF;
                if (r + g + b > 40) return Color.FromArgb(r, g, b);
            }
        }
        catch { }
        return ColorTranslator.FromHtml("#0f766e");
    }

    /// <summary>Systemeinstellung „Animationseffekte“ (SPI_GETCLIENTAREAANIMATION).</summary>
    public static bool ClientAreaAnimationEnabled()
    {
        try
        {
            int enabled = 1;
            if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0))
                return enabled != 0;
        }
        catch { }
        return true;
    }

    /// <summary>Windows-Einstellung „Transparenzeffekte“ (Personalisierung).</summary>
    public static bool SystemTransparencyEnabled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (k?.GetValue("EnableTransparency") is int v) return v != 0;
        }
        catch { }
        return true;
    }

    /// <summary>
    /// Acrylic-Blur hinter dem Fenster.
    /// Win11: SYSTEMBACKDROP Acrylic + Frame in Client (Schwarz = Glas).
    /// Überall: SetWindowCompositionAttribute ACCENT_ENABLE_ACRYLICBLURBEHIND mit GradientColor AABBGGRR.
    /// Der Client darf keine opake Fläche darüber malen – sonst bleibt nur Grau.
    /// </summary>
    public static bool TryEnableAcrylic(IntPtr hwnd, Color tint, byte alpha)
    {
        if (!SystemTransparencyEnabled()) return false;
        bool any = false;

        // 1) Win11 22H2+: Acrylic-Systembackdrop
        try
        {
            int acrylic = DWMSBT_TRANSIENTWINDOW;
            if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref acrylic, sizeof(int)) == 0)
                any = true;
        }
        catch { }

        // 2) Frame in Client: reine Schwarz-Pixel = Glas (Blur/Tint sichtbar)
        try
        {
            var m = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            if (DwmExtendFrameIntoClientArea(hwnd, ref m) == 0) any = true;
        }
        catch { }

        // 3) Composition Acrylic (Win10 + Win11) – Tint mit Alpha (AABBGGRR)
        try
        {
            int abgr = (alpha << 24) | (tint.B << 16) | (tint.G << 8) | tint.R;
            var policy = new AccentPolicy
            {
                AccentState = ACCENT_ENABLE_ACRYLICBLURBEHIND,
                // 2 = gesamte Fensterfläche (ohne Flags oft nur Rand / flacher Tint ohne Blur)
                AccentFlags = 2,
                GradientColor = abgr,
            };
            int size = Marshal.SizeOf<AccentPolicy>();
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, p, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WCA_ACCENT_POLICY,
                    Data = p,
                    SizeOfData = size,
                };
                if (SetWindowCompositionAttribute(hwnd, ref data) != 0)
                    return true;
                policy.AccentState = ACCENT_ENABLE_BLURBEHIND;
                Marshal.StructureToPtr(policy, p, false);
                if (SetWindowCompositionAttribute(hwnd, ref data) != 0)
                    return true;
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        catch { }

        return any;
    }

    /// <summary>Acrylic/Blur und Frame-Erweiterung zurücksetzen.</summary>
    public static void DisableAcrylic(IntPtr hwnd)
    {
        try
        {
            int none = DWMSBT_NONE;
            _ = DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref none, sizeof(int));
        }
        catch { }
        try
        {
            var m = new Margins { Left = 0, Right = 0, Top = 0, Bottom = 0 };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref m);
        }
        catch { }
        try
        {
            var policy = new AccentPolicy { AccentState = ACCENT_DISABLED };
            int size = Marshal.SizeOf<AccentPolicy>();
            IntPtr p = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(policy, p, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WCA_ACCENT_POLICY,
                    Data = p,
                    SizeOfData = size,
                };
                _ = SetWindowCompositionAttribute(hwnd, ref data);
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        catch { }
    }

    /// <summary>Ob Acrylic-API grundsätzlich aufrufbar wirkt (ohne Fenster zu ändern).</summary>
    public static bool AcrylicApiAvailable()
    {
        if (!SystemTransparencyEnabled()) return false;
        try
        {
            // user32 export exists on Win10+
            return GetProcAddress(GetModuleHandle("user32.dll"), "SetWindowCompositionAttribute") != IntPtr.Zero;
        }
        catch { return false; }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string lpModuleName);
    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern IntPtr GetProcAddress(IntPtr hModule, string procName);
}

/// <summary>Segoe Fluent Icons (Win11), Fallback Segoe MDL2 Assets (Win10).</summary>
static class FluentIcons
{
    static string? _family;

    public static string FontFamily
    {
        get
        {
            if (_family != null) return _family;
            foreach (var name in new[] { "Segoe Fluent Icons", "Segoe MDL2 Assets" })
            {
                try
                {
                    foreach (var f in System.Drawing.FontFamily.Families)
                    {
                        if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))
                        {
                            _family = name;
                            return _family;
                        }
                    }
                }
                catch { }
            }
            _family = "Segoe MDL2 Assets";
            return _family;
        }
    }

    // Gleiche Codepoints in Fluent und MDL2
    public const string ChevronLeft = "\uE76B";
    public const string ChevronRight = "\uE76C";
    public const string ChevronUp = "\uE70E";
    public const string ChevronDown = "\uE70D";
    public const string ChromeClose = "\uE711";
    public const string Pin = "\uE840";
    public const string PinUnpin = "\uE718";
    public const string Brightness = "\uE706"; // Sonne
    public const string QuietHours = "\uE708"; // Mond
    public const string SoftAP = "\uE7F4";     // Bildschirm / System
    public const string Clock = "\uE823";
    public const string Play = "\uE768";
    public const string Pause = "\uE769";
    public const string Stop = "\uE71A";
    public const string Color = "\uE790";      // Farbpalette / Akzent
    public const string Glass = "\uEA86";      // Fog / Glas
}

/// <summary>Farben wie im iOS-Widget, hell/dunkel nach Windows-Einstellung „App-Modus“, plus Windows-Akzent.</summary>
sealed class Theme
{
    public bool Dark { get; private init; }
    public Color Bg, Text, Muted, Faint, In, Out, Warn, Break, Line, TodayBg, Go, Stop, BtnText, Hover;
    public Color Accent, AccentHover, AccentPressed, AccentText, Overtime, ProgressTrack, TodayStripe;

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

    /// <summary>Theme zur gewählten Darstellung inkl. Akzent (Hex oder null = Windows).</summary>
    public static Theme For(string? mode, string? accentHex = null)
    {
        var baseTh = mode switch
        {
            ThemeModes.Light => LightTheme,
            ThemeModes.Dark => DarkTheme,
            _ => Current(),
        };
        return baseTh.WithAccent(ResolveAccent(accentHex));
    }

    /// <summary>Gespeicherte Farbe oder Windows-Akzent.</summary>
    public static Color ResolveAccent(string? accentHex)
    {
        if (AccentColors.TryParseRgb(accentHex, out int r, out int g, out int b))
            return Color.FromArgb(r, g, b);
        return Native.GetAccentColor();
    }

    public Theme WithAccent(Color accent)
    {
        var a = accent;
        // Lesbarkeit: sehr helle/dunkle Akzente etwas anheben
        if (Dark && PerceivedLuminance(a) < 0.35f) a = ControlPaint.Light(a, 0.35f);
        if (!Dark && PerceivedLuminance(a) > 0.75f) a = ControlPaint.Dark(a, 0.15f);
        var textOnAccent = AccentColors.UseDarkTextOn(a.R, a.G, a.B) ? Color.Black : Color.White;
        return new Theme
        {
            Dark = Dark,
            Bg = Bg, Text = Text, Muted = Muted, Faint = Faint, In = In, Out = Out, Warn = Warn, Break = Break,
            Line = Line, TodayBg = Blend(a, Bg, Dark ? 0.82f : 0.88f), Go = Go, Stop = Stop, BtnText = BtnText,
            Hover = Blend(a, Bg, Dark ? 0.78f : 0.90f),
            Accent = a,
            AccentHover = ControlPaint.Light(a, 0.12f),
            AccentPressed = ControlPaint.Dark(a, 0.08f),
            AccentText = textOnAccent,
            Overtime = Dark ? H("#2dd4bf") : H("#0d9488"),
            ProgressTrack = Dark ? H("#334155") : H("#e2e8f0"),
            TodayStripe = a,
        };
    }

    static float PerceivedLuminance(Color c) => (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) / 255f;

    public static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t),
        (int)(a.G + (b.G - a.G) * t),
        (int)(a.B + (b.B - a.B) * t));

    /// <summary>Farben für Eingabefelder und Schaltflächen in Dialogen.</summary>
    public Color InputBg => Dark ? ColorTranslator.FromHtml("#1e293b") : SystemColors.Window;
    public Color ErrorText => Dark ? ColorTranslator.FromHtml("#f87171") : Color.FromArgb(185, 28, 28);

    public static readonly Theme LightTheme = new()
    {
        Dark = false,
        Bg = H("#ffffff"), Text = H("#0f172a"), Muted = H("#64748b"), Faint = H("#94a3b8"),
        In = H("#0f766e"), Out = H("#64748b"), Warn = H("#b45309"), Break = H("#a16207"),
        Line = H("#e2e8f0"), TodayBg = H("#ccfbf1"), Go = H("#16a34a"), Stop = H("#dc2626"), BtnText = Color.White, Hover = H("#f1f5f9"),
        Accent = H("#0f766e"), AccentHover = H("#0d9488"), AccentPressed = H("#0f766e"), AccentText = Color.White,
        Overtime = H("#0d9488"), ProgressTrack = H("#e2e8f0"), TodayStripe = H("#0f766e"),
    };

    public static readonly Theme DarkTheme = new()
    {
        Dark = true,
        Bg = H("#0f172a"), Text = H("#f1f5f9"), Muted = H("#94a3b8"), Faint = H("#64748b"),
        In = H("#2dd4bf"), Out = H("#94a3b8"), Warn = H("#fbbf24"), Break = H("#facc15"),
        Line = H("#334155"), TodayBg = H("#134e4a"), Go = H("#16a34a"), Stop = H("#ef4444"), BtnText = Color.White, Hover = H("#1e293b"),
        Accent = H("#2dd4bf"), AccentHover = H("#5eead4"), AccentPressed = H("#14b8a6"), AccentText = Color.Black,
        Overtime = H("#2dd4bf"), ProgressTrack = H("#334155"), TodayStripe = H("#2dd4bf"),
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

/// <summary>
/// Tray-Symbole: Statusfarbe + optionaler Fortschrittsring. Pro DPI gezeichnet; HICON per DestroyIcon freigeben.
/// </summary>
static class TrayIcons
{
    public static Icon Make(Color fill, bool hollow, double progress01 = -1, Color? ringColor = null, bool overTarget = false)
    {
        int n = Math.Max(16, SystemInformation.SmallIconSize.Width);
        // Mehrere gängige Tray-Größen scharf: mindestens 32, an DPI koppeln
        int dpi = 96;
        try { dpi = (int)Math.Round(96f * (n / 16f)); } catch { }
        if (n < 32) n = 32;
        using var bmp = new Bitmap(n, n, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            float pad = n * 0.10f;
            var r = new RectangleF(pad, pad, n - 2 * pad, n - 2 * pad);
            Color textColor = Color.White;
            if (hollow)
            {
                using var pen = new Pen(fill, Math.Max(1.5f, n * 0.10f));
                var ri = RectangleF.Inflate(r, -n * 0.04f, -n * 0.04f);
                g.DrawEllipse(pen, ri);
                textColor = fill;
            }
            else
            {
                using var b = new SolidBrush(fill);
                g.FillEllipse(b, r);
            }

            if (progress01 >= 0)
            {
                float p = (float)Math.Clamp(progress01, 0, 1);
                Color ring = ringColor ?? (overTarget ? ColorTranslator.FromHtml("#2dd4bf") : ColorTranslator.FromHtml("#38bdf8"));
                float thick = Math.Max(1.8f, n * 0.11f);
                using var track = new Pen(Color.FromArgb(70, Color.White), thick) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                using var prog = new Pen(ring, thick) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                var rr = RectangleF.Inflate(r, n * 0.02f, n * 0.02f);
                g.DrawArc(track, rr, -90, 360);
                if (p > 0.001f) g.DrawArc(prog, rr, -90, p * 360f);
            }

            using var f = new Font("Segoe UI", n * 0.48f, FontStyle.Bold, GraphicsUnit.Pixel);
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
