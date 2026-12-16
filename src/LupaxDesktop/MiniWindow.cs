using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using Lupax.Core;
using Microsoft.Win32;

namespace LupaxDesktop;

/// <summary>
/// Mini-Fenster: Kopf „LUPAX“ + Statusfarbe, große Live-Zeit, Kommen/Gehen, darunter Kontostand und Woche Mo–So.
/// Komplett selbst gezeichnet (keine Standard-Steuerelemente), damit hell/dunkel und hohe DPI einheitlich aussehen.
/// </summary>
sealed class MiniWindow : Form
{
    const int LogicalWidth = 340;
    const int Pad = 16;
    const int RowH = 24;
    /// <summary>Breite der fünf Kopf-Buttons (Kompakt, Theme, Akzent, Pin, Close) inkl. Abstände.</summary>
    const int HeaderBtnsW = 126;

    enum Hit { None, Msg, Status, Title, Toggle, Break, Prev, Next, Today, Compact, Pin, Close, Theme, Accent, Progress }

    readonly TrayApp _app;
    readonly Dictionary<Hit, Rectangle> _hits = new();
    Hit _hover = Hit.None, _down = Hit.None;
    Theme _theme;
    bool _glassOn;
    /// <summary>Glas gewünscht, aber API/System lässt es nicht zu.</summary>
    public bool GlassUnsupported { get; private set; }
    readonly ToolTip _tip = new() { InitialDelay = 400, ReshowDelay = 200, AutoPopDelay = 6000 };
    Font _fClock = null!, _fButtonSmall = null!, _fHeadSmall = null!, _fBrand = null!, _fStatus = null!, _fKonto = null!, _fSmall = null!, _fTime = null!, _fButton = null!, _fHead = null!, _fRow = null!, _fRowBold = null!, _fIcon = null!, _fNav = null!;
    int _fontDpi;
    System.Windows.Forms.Timer? _heightAnim;
    int _animFromH, _animToH;
    long _animStartMs;
    const int HeightAnimMs = 180;
    string? _progressTip;
    /// <summary>Offscreen-Puffer für Glas (32bpp PArgb) – ein Blit, kein Flicker.</summary>
    Bitmap? _glassBuf;
    Size _glassBufSize;
    Rectangle _clockRect;

    public bool AllowClose { get; set; }
    /// <summary>&gt; 0: ein Dialog/Popup liegt davor – Fenster nicht bei Fokusverlust ausblenden.</summary>
    public int HoldOpen { get; set; }
    // Volltexte, wenn eine Zeile im Fenster gekürzt (…) dargestellt wird
    string? _msgFull, _statusFull, _titleFull;
    bool _msgWarn;

    public MiniWindow(TrayApp app)
    {
        _app = app;
        _theme = Theme.For(app.ThemeMode, app.AccentColorHex);
        Text = "Lupax";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = _theme.Bg;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }
        EnsureFonts();
        Size = new Size(S(LogicalWidth), S(440));
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    float K => DeviceDpi / 96f;
    int S(float v) => (int)Math.Round(v * K);

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW: nicht in Alt+Tab / Taskleiste
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.RoundCorners(Handle, _theme.Dark, _theme.Line);
        ApplyGlass();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // Bei Glas keinen opaken System-Hintergrund über das Acrylic legen.
        if (_glassOn) return;
        base.OnPaintBackground(e);
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_ERASEBKGND = 0x0014;
        if (m.Msg == WM_ERASEBKGND && _glassOn)
        {
            m.Result = (IntPtr)1; // kein Löschen → kein Flicker mit Acrylic
            return;
        }
        base.WndProc(ref m);
    }

    void DisposeGlassBuf()
    {
        _glassBuf?.Dispose();
        _glassBuf = null;
        _glassBufSize = Size.Empty;
    }

    /// <summary>Nur die Live-Zeit neu zeichnen (1‑s-Tick), nicht das ganze Fenster.</summary>
    public void InvalidateClock()
    {
        if (IsDisposed || !Visible) return;
        if (_clockRect.Width > 0 && _clockRect.Height > 0)
            Invalidate(_clockRect);
        else
            Invalidate();
    }

    void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.VisualStyle && e.Category != UserPreferenceCategory.Color) return;
        try
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(ApplyTheme));
        }
        catch { }
    }

    /// <summary>Darstellung (System/Hell/Dunkel) neu anwenden.</summary>
    public void ApplyTheme()
    {
        if (IsDisposed) return;
        _theme = Theme.For(_app.ThemeMode, _app.AccentColorHex);
        if (IsHandleCreated) Native.RoundCorners(Handle, _theme.Dark, _theme.Line);
        ApplyGlass();
        _hover = Hit.None;
        _tip.SetToolTip(this, null);
        Invalidate();
    }

    /// <summary>Acrylic/Glas nach GlassIntensity und Systemfähigkeit an/aus.</summary>
    public void ApplyGlass()
    {
        if (IsDisposed) return;
        int intensity = _app.GlassIntensity;
        bool want = GlassEffect.IsEnabled(intensity);
        bool ok = false;
        if (want && IsHandleCreated)
        {
            // Hell: weißlicher Tint, Dunkel: dunkler Tint; Alpha aus Intensität (hoch = sehr transparent)
            var tint = _theme.Dark ? Color.FromArgb(20, 24, 36) : Color.FromArgb(255, 255, 255);
            ok = Native.TryEnableAcrylic(Handle, tint, GlassEffect.AcrylicTintAlpha(intensity));
        }
        if (want && ok)
        {
            _glassOn = true;
            GlassUnsupported = false;
            // Schwarz + ExtendFrame = Glas. Kein opakes DoubleBuffer darüber – eigener Puffer in OnPaint.
            BackColor = Color.Black;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, false);
            SetStyle(ControlStyles.Opaque, true);
            DoubleBuffered = false;
        }
        else
        {
            if (IsHandleCreated) Native.DisableAcrylic(Handle);
            _glassOn = false;
            GlassUnsupported = want;
            BackColor = _theme.Bg;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            SetStyle(ControlStyles.Opaque, false);
            DoubleBuffered = true;
            DisposeGlassBuf();
        }
        if (IsHandleCreated) Native.RoundCorners(Handle, _theme.Dark, _theme.Line);
        Invalidate();
    }

    /// <summary>Ob Acrylic gerade aktiv ist (sichtbares Glas).</summary>
    public bool GlassActive => _glassOn;

    /// <summary>Karten/Zeilen: bei Glas deckendere Fläche zur Lesbarkeit (nicht der Fenstertint).</summary>
    Color CardFill(Color solid)
    {
        if (!_glassOn) return solid;
        // Opake „Milchglas“-Karten auf dem echten Blur (kein Alpha-Blend gegen Schwarz → Grau)
        if (_theme.Dark)
            return Theme.Blend(solid, Color.FromArgb(40, 48, 64), 0.35f);
        return Theme.Blend(solid, Color.White, 0.55f);
    }

    Color PanelFill(Color solid) => CardFill(solid);

    void EnsureFonts()
    {
        if (_fontDpi == DeviceDpi && _fBrand != null) return;
        foreach (var f in new[] { _fClock, _fButtonSmall, _fHeadSmall, _fBrand, _fStatus, _fKonto, _fSmall, _fTime, _fButton, _fHead, _fRow, _fRowBold, _fIcon, _fNav }) f?.Dispose();
        _fontDpi = DeviceDpi;
        Font F(string name, float px, FontStyle st = FontStyle.Regular) => new(name, px * K, st, GraphicsUnit.Pixel);
        string icons = FluentIcons.FontFamily;
        _fBrand = F("Segoe UI", 12.5f, FontStyle.Bold);
        _fStatus = F("Segoe UI Semibold", 12f);
        _fKonto = F("Segoe UI Semibold", 20f);
        _fSmall = F("Segoe UI", 11.5f);
        _fTime = F("Segoe UI Semibold", 34f);
        _fButton = F("Segoe UI Semibold", 17f);
        _fButtonSmall = F("Segoe UI Semibold", 15f);
        _fClock = F(icons, 18f);
        _fHead = F("Segoe UI Semibold", 12.5f);
        _fHeadSmall = F("Segoe UI Semibold", 11f);
        _fRow = F("Segoe UI", 12.5f);
        _fRowBold = F("Segoe UI Semibold", 12.5f);
        _fIcon = F(icons, 11f);
        _fNav = F(icons, 11f);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        EnsureFonts();
        UpdateView();
    }

    // ------------------------------------------------------------ Anzeigen / Position

    public void ShowNearTray()
    {
        ApplyTopMost();
        UpdateLayoutSize();
        ApplySavedOrDefaultPlacement(preferCursorScreen: true);
        if (!Visible) Show();
        Activate();
    }

    public void ApplyTopMost()
    {
        TopMost = _app.AlwaysOnTop;
        Invalidate();
    }

    static ScreenArea ToArea(Screen s) =>
        new(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height, s.Primary, s.DeviceName);

    IReadOnlyList<ScreenArea> AllScreenAreas() => Screen.AllScreens.Select(ToArea).ToList();

    /// <summary>
    /// Gespeicherte Position wiederherstellen (angeheftet oder nicht); sonst unten rechts
    /// am Cursor-/Primary-Monitor. Ungültige Speicherposition (Monitor weg) → Fallback.
    /// </summary>
    void ApplySavedOrDefaultPlacement(bool preferCursorScreen)
    {
        var st = _app.Store.Settings;
        var screens = AllScreenAreas();
        ScreenArea? pref = null;
        if (preferCursorScreen)
        {
            try { pref = ToArea(Screen.FromPoint(Cursor.Position)); } catch { }
        }
        var r = WindowPlacement.Resolve(
            st.WindowLeft, st.WindowTop, Width, Height, screens,
            preferredFallback: pref, savedDeviceName: st.WindowScreen, margin: S(12),
            headerHeight: S(WindowPlacement.DefaultHeaderHeight));
        Location = new Point(r.X, r.Y);
    }

    void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        try
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed) return;
                ApplySavedOrDefaultPlacement(preferCursorScreen: false);
                if (Visible) _app.SaveWindowPosition(Location, Screen.FromControl(this).DeviceName);
            }));
        }
        catch { }
    }

    /// <summary>Neu zeichnen; bei geänderter Höhe (Kompaktmodus / 7 Tage) Größe anpassen.</summary>
    public void UpdateView(bool animateHeight = false)
    {
        if (IsDisposed) return;
        EnsureFonts();
        int targetH = S(Render(null));
        if (animateHeight && Visible && Native.ClientAreaAnimationEnabled() && Math.Abs(Height - targetH) > 2)
            StartHeightAnimation(Height, targetH);
        else
        {
            StopHeightAnimation();
            ApplyLayoutSize(targetH);
        }
        Invalidate();
    }

    void StartHeightAnimation(int fromH, int toH)
    {
        _animFromH = fromH;
        _animToH = toH;
        _animStartMs = Environment.TickCount64;
        _heightAnim ??= new System.Windows.Forms.Timer { Interval = 15 };
        _heightAnim.Tick -= OnHeightAnimTick;
        _heightAnim.Tick += OnHeightAnimTick;
        _heightAnim.Start();
    }

    void StopHeightAnimation()
    {
        if (_heightAnim == null) return;
        _heightAnim.Stop();
        _heightAnim.Tick -= OnHeightAnimTick;
    }

    void OnHeightAnimTick(object? sender, EventArgs e)
    {
        if (IsDisposed) { StopHeightAnimation(); return; }
        double t = (Environment.TickCount64 - _animStartMs) / (double)HeightAnimMs;
        if (t >= 1)
        {
            StopHeightAnimation();
            ApplyLayoutSize(_animToH);
            Invalidate();
            return;
        }
        // Ease-out cubic
        double u = 1 - Math.Pow(1 - t, 3);
        int h = (int)Math.Round(_animFromH + (_animToH - _animFromH) * u);
        ApplyLayoutSize(h);
        Invalidate();
    }

    /// <summary>
    /// Fensterhöhe an den Inhalt anpassen. Location.X/Y bleiben gleich (Oberkante fest);
    /// nur wenn das Expandieren unter die WorkingArea schieben würde, nach oben klemmen.
    /// </summary>
    void UpdateLayoutSize() => ApplyLayoutSize(S(Render(null)));

    void ApplyLayoutSize(int h)
    {
        EnsureFonts();
        var sz = new Size(S(LogicalWidth), h);
        if (Size == sz) return;
        int left = Left, top = Top;
        Size = sz;
        // Size kann unter manchen DPI/WM-Bedingungen die Position anfassen – explizit zurücksetzen.
        Location = new Point(left, top);
        if (!Visible) return;
        var screens = AllScreenAreas();
        var host = WindowPlacement.FindHost(screens, Left, Top, Width, Height, S(WindowPlacement.DefaultHeaderHeight), _app.Store.Settings.WindowScreen)
                   ?? WindowPlacement.FindHost(screens, Left, Top, Width, Height, S(WindowPlacement.DefaultHeaderHeight));
        if (host != null)
        {
            var c = WindowPlacement.Clamp(Left, Top, Width, Height, host.Value);
            // Oberkante möglichst halten: nur Y anpassen wenn nötig (Expand über unteren Rand).
            if (c.Y != Top || c.X != Left) Location = new Point(c.X, c.Y);
        }
        if (Left != left || Top != top)
            _app.SaveWindowPosition(Location, Screen.FromControl(this).DeviceName);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // Kein Auto-Hide mehr: „Anheften“ steuert nur TopMost. Position merken.
        if (Visible)
        {
            try { _app.SaveWindowPosition(Location, Screen.FromControl(this).DeviceName); } catch { }
        }
        _app.NotifyWindowDeactivated();
    }

    protected override void OnResizeEnd(EventArgs e)
    {
        base.OnResizeEnd(e);
        _app.SaveWindowPosition(Location, Screen.FromControl(this).DeviceName);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Hide();
        else if (e.KeyCode == Keys.Left) _app.PrevWeek();
        else if (e.KeyCode == Keys.Right) _app.NextWeek();
        else if (e.KeyCode == Keys.Home) _app.TodayWeek();
        else if (e.KeyCode == Keys.F5) _ = _app.RefreshAsync(true);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Alt+F4 o. Ä. blendet nur aus; Beenden über das Tray-Menü.
        if (!AllowClose && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); return; }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            StopHeightAnimation();
            _heightAnim?.Dispose();
            DisposeGlassBuf();
            _tip.Dispose();
            foreach (var f in new[] { _fClock, _fButtonSmall, _fHeadSmall, _fBrand, _fStatus, _fKonto, _fSmall, _fTime, _fButton, _fHead, _fRow, _fRowBold, _fIcon, _fNav }) f?.Dispose();
        }
        base.Dispose(disposing);
    }

    // ------------------------------------------------------------ Maus

    Hit HitAt(Point p)
    {
        foreach (var kv in _hits) if (kv.Value.Contains(p)) return kv.Key;
        return Hit.None;
    }

    bool IsHitEnabled(Hit h) => h switch
    {
        Hit.Toggle => !_app.Busy,
        Hit.Msg => _msgFull != null,
        Hit.Status => false,
        Hit.Title => false,
        Hit.Break => !_app.Busy && _app.State.Status?.StampedIn == true && !_app.NeedsSetup,
        Hit.Prev => !_app.CompactMode && _app.WeekOffset > -Format.MaxBackWeeks,
        Hit.Next => !_app.CompactMode && _app.WeekOffset < 0,
        Hit.Today => !_app.CompactMode && _app.WeekOffset != 0,
        Hit.None => false,
        _ => true,
    };

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var h = HitAt(e.Location);
        if (!IsHitEnabled(h)) h = Hit.None;
        var raw = HitAt(e.Location);
        if (h != _hover)
        {
            _hover = h;
            Cursor = h == Hit.None ? Cursors.Default : Cursors.Hand;
            Invalidate();
        }
        var tip = TipFor(raw);
        if (tip != _tipText) { _tipText = tip; _tip.SetToolTip(this, tip); }
    }

    string? _tipText;

    string? TipFor(Hit h) => h switch
    {
        Hit.Theme => "Darstellung: " + ThemeModes.Name(_app.ThemeMode) + " – klicken für " + ThemeModes.Name(ThemeModes.Next(_app.ThemeMode)),
        Hit.Accent => "Akzentfarbe" + (GlassEffect.IsEnabled(_app.GlassIntensity) ? " · Glas " + GlassEffect.PercentLabel(_app.GlassIntensity) : ""),
        Hit.Compact => _app.CompactMode ? "Wochenansicht anzeigen" : "Kompaktmodus",
        Hit.Pin => _app.AlwaysOnTop ? "Immer im Vordergrund: an (über anderen Fenstern)" : "Immer im Vordergrund (Anheften)",
        Hit.Close => "In die Taskleiste ausblenden (Esc)",
        Hit.Msg => _msgFull != null ? _msgFull + "\n(klicken für den ganzen Hinweis)" : null,
        Hit.Status => _statusFull,
        Hit.Title => _titleFull,
        Hit.Progress => _progressTip,
        Hit.Break => _app.State.Status?.StampedIn == true ? (_app.State.Status.OnBreak ? "Pause beenden und weiterarbeiten" : "Pause starten") : null,
        Hit.Prev => "Vorherige Woche (←)",
        Hit.Next => _app.WeekOffset < 0 ? "Nächste Woche (→)" : null,
        Hit.Today => _app.WeekOffset != 0 ? "Zur aktuellen Woche (Pos1)" : null,
        _ => null,
    };

    Color BtnFill(Hit hit, Color baseColor)
    {
        if (_app.Busy && hit is Hit.Toggle or Hit.Break) return Color.FromArgb(150, baseColor);
        if (_down == hit) return Theme.Blend(baseColor, Color.Black, 0.18f);
        if (_hover == hit) return ControlPaint.Light(baseColor, 0.12f);
        return baseColor;
    }

    void FillHot(Graphics g, Rectangle rect, Hit hit, int radius)
    {
        if (_hover != hit && _down != hit) return;
        Color c = _down == hit ? Theme.Blend(_theme.Accent, _theme.Bg, 0.55f) : _theme.Hover;
        using var hb = new SolidBrush(PanelFill(c));
        using var hp = RoundRect(rect, radius);
        g.FillPath(hb, hp);
    }

    /// <summary>GDI+-StringFormat: eine Zeile, Ellipsis, gleiche Messung wie DrawString.</summary>
    static StringFormat GlassSf(StringAlignment align) => new(StringFormat.GenericTypographic)
    {
        Alignment = align,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter,
        FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces,
    };

    /// <summary>Breite mit demselben Renderer messen, der später zeichnet.</summary>
    int MeasureDrawWidth(Graphics g, string s, Font f)
    {
        if (_glassOn)
        {
            using var sf = GlassSf(StringAlignment.Near);
            return (int)Math.Ceiling(g.MeasureString(s, f, PointF.Empty, sf).Width);
        }
        return TextW(s, f);
    }

    /// <summary>
    /// Glyph (wie 1.2.6: ▶ ■ ❚❚) + Text als eine Gruppe horizontal/vertikal zentriert; fester DPI-Abstand.
    /// </summary>
    void DrawCenteredGlyphLabel(Graphics g, Rectangle r, string glyph, string text, Font font, Color color)
    {
        int gap = Math.Max(1, S(5));
        int gw = MeasureDrawWidth(g, glyph, font);
        int tw = MeasureDrawWidth(g, text, font);
        int total = gw + gap + tw;
        int x = r.X + Math.Max(0, (r.Width - total) / 2);
        var gr = new Rectangle(x, r.Y, Math.Max(gw, 1), r.Height);
        // Restbreite für Text (NoWrap) – nie zu schmal durch Measure/Draw-Mismatch
        int textLeft = x + gw + gap;
        var tr = new Rectangle(textLeft, r.Y, Math.Max(tw + S(4), r.Right - textLeft), r.Height);
        if (_glassOn)
        {
            using var br = new SolidBrush(color);
            using var sfC = GlassSf(StringAlignment.Center);
            using var sfL = GlassSf(StringAlignment.Near);
            g.DrawString(glyph, font, br, gr, sfC);
            g.DrawString(text, font, br, tr, sfL);
        }
        else
        {
            TextRenderer.DrawText(g, glyph, font, gr, color, TfCenter);
            TextRenderer.DrawText(g, text, font, tr, color, TfLeft);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover != Hit.None) { _hover = Hit.None; Cursor = Cursors.Default; Invalidate(); }
        if (_tipText != null) { _tipText = null; _tip.SetToolTip(this, null); }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _down = HitAt(e.Location);
        if (_down is Hit.Status or Hit.Title or Hit.Progress || (_down == Hit.Msg && _msgFull == null)) _down = Hit.None;
        if (_down != Hit.None) Invalidate();
        if (_down == Hit.None)
        {
            // Fenster an freien Stellen verschieben (Position wird bei „Immer im Vordergrund“ gemerkt).
            Native.ReleaseCapture();
            Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        var h = HitAt(e.Location);
        var d = _down;
        _down = Hit.None;
        Invalidate();
        if (h != d || !IsHitEnabled(h)) return;
        switch (h)
        {
            case Hit.Toggle: _ = _app.ToggleAsync(); break;
            case Hit.Msg: if (_msgFull != null) _app.ShowHint(_msgFull, _msgWarn); break;
            case Hit.Break: _ = _app.ToggleBreakAsync(); break;
            case Hit.Prev: _app.PrevWeek(); break;
            case Hit.Next: _app.NextWeek(); break;
            case Hit.Today: _app.TodayWeek(); break;
            case Hit.Compact: _app.SetCompactMode(!_app.CompactMode); break;
            case Hit.Pin: _app.SetAlwaysOnTop(!_app.AlwaysOnTop); break;
            case Hit.Close: Hide(); break;
            case Hit.Theme: _app.SetThemeMode(ThemeModes.Next(_app.ThemeMode)); break;
            case Hit.Accent: _app.ShowAccentPicker(); break;
        }
    }

    // ------------------------------------------------------------ Zeichnen

    protected override void OnPaint(PaintEventArgs e)
    {
        EnsureFonts();
        if (_glassOn)
        {
            // Gesamtes Client in 32bpp-Puffer, dann ein Blit – kein Flicker trotz ausem DoubleBuffer.
            var sz = ClientSize;
            if (_glassBuf == null || _glassBufSize != sz)
            {
                DisposeGlassBuf();
                _glassBuf = new Bitmap(Math.Max(1, sz.Width), Math.Max(1, sz.Height), PixelFormat.Format32bppPArgb);
                _glassBufSize = sz;
            }
            using (var g = Graphics.FromImage(_glassBuf))
            {
                // Reines Schwarz = Acrylic/ExtendFrame-Glas. Kein Theme-Wash.
                g.Clear(Color.Black);
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.CompositingMode = CompositingMode.SourceOver;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Render(g);
                using var pen = new Pen(Color.FromArgb(90, _theme.Line));
                g.SmoothingMode = SmoothingMode.None;
                g.DrawRectangle(pen, 0, 0, sz.Width - 1, sz.Height - 1);
            }
            e.Graphics.CompositingMode = CompositingMode.SourceCopy;
            e.Graphics.DrawImageUnscaled(_glassBuf, 0, 0);
            return;
        }

        var g2 = e.Graphics;
        g2.Clear(_theme.Bg);
        g2.SmoothingMode = SmoothingMode.AntiAlias;
        Render(g2);
        using var pen2 = new Pen(_theme.Line);
        g2.SmoothingMode = SmoothingMode.None;
        g2.DrawRectangle(pen2, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    const TextFormatFlags TfLeft = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    const TextFormatFlags TfRight = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    const TextFormatFlags TfCenter = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    /// <summary>Farbe a mit Anteil t in Richtung b mischen (GDI-Text kennt keine Transparenz).</summary>
    static Color Blend(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    static int TextW(string s, Font f) => TextRenderer.MeasureText(s, f, new Size(int.MaxValue, int.MaxValue), TfLeft).Width;

    /// <summary>
    /// Berechnet das Layout (in logischen 96-dpi-Pixeln) und zeichnet, wenn g gesetzt ist. Liefert die logische Höhe.
    /// Layout und Zeichnen teilen sich so denselben Code.
    /// </summary>
    int Render(Graphics? g)
    {
        var th = _theme;
        var now = Js.Now();
        var state = _app.State;
        var st = state.Status;
        bool stampedIn = st?.StampedIn == true;
        var statusText = _app.StatusLine(out _, out bool onBreak);
        var statusColor = _app.NeedsSetup || (st == null && state.Offline) ? th.Warn : stampedIn ? (onBreak ? th.Break : th.In) : th.Out;
        if (g != null) _hits.Clear();

        int W = LogicalWidth;
        int y = 12;
        Rectangle R(int x, int yy, int w, int h) => new(S(x), S(yy), S(w), S(h));
        void Txt(string s, Font f, Rectangle r, Color c, TextFormatFlags fl)
        {
            if (g == null) return;
            // Bei Glas: GDI+ AntiAlias (ClearType/TextRenderer stanzt Löcher in den Blur)
            if (_glassOn)
            {
                using var br = new SolidBrush(c);
                using var sf = GlassSf(
                    fl.HasFlag(TextFormatFlags.HorizontalCenter) ? StringAlignment.Center
                    : fl.HasFlag(TextFormatFlags.Right) ? StringAlignment.Far : StringAlignment.Near);
                g.DrawString(s, f, br, (RectangleF)r, sf);
            }
            else TextRenderer.DrawText(g, s, f, r, c, fl | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        }

        // ---- Kopf: LUPAX + Status (Farbe), rechts Kompakt / Theme / Akzent / Pin / Close
        {
            var close = R(W - Pad - 22, y - 2, 22, 22);
            var pin = R(W - Pad - 48, y - 2, 22, 22);
            var accentBtn = R(W - Pad - 74, y - 2, 22, 22);
            var themeBtn = R(W - Pad - 100, y - 2, 22, 22);
            var compactBtn = R(W - Pad - HeaderBtnsW, y - 2, 22, 22);
            int brandW = (int)Math.Ceiling(TextW("LUPAX", _fBrand) / K) + 2;
            Txt("LUPAX", _fBrand, R(Pad, y, brandW, 18), th.Text, TfLeft);
            // Status direkt neben dem Titel, bis vor die Kopf-Buttons (Ellipse + Tooltip)
            int statusLeft = Pad + brandW + 8;
            int statusMax = Math.Max(24, W - Pad - HeaderBtnsW - 6 - statusLeft);
            string headStatus = "● " + statusText;
            if (g != null)
            {
                bool cut = TextW(headStatus, _fStatus) > S(statusMax);
                _statusFull = cut ? statusText : null;
                _hits[Hit.Status] = R(statusLeft, y, statusMax, 18);
                Txt(headStatus, _fStatus, R(statusLeft, y, statusMax, 18), statusColor, TfLeft);

                _hits[Hit.Close] = close;
                _hits[Hit.Pin] = pin;
                _hits[Hit.Accent] = accentBtn;
                _hits[Hit.Theme] = themeBtn;
                _hits[Hit.Compact] = compactBtn;
                string themeGlyph = _app.ThemeMode switch
                {
                    ThemeModes.Light => FluentIcons.Brightness,
                    ThemeModes.Dark => FluentIcons.QuietHours,
                    _ => FluentIcons.SoftAP,
                };
                string compactGlyph = _app.CompactMode ? FluentIcons.ChevronDown : FluentIcons.ChevronUp;
                bool accentCustom = _app.AccentColorHex != null;
                foreach (var (hit, rect, glyph, color) in new[]
                {
                    (Hit.Compact, compactBtn, compactGlyph, _app.CompactMode ? th.Accent : th.Muted),
                    (Hit.Theme, themeBtn, themeGlyph, th.Muted),
                    (Hit.Accent, accentBtn, FluentIcons.Color, accentCustom || GlassEffect.IsEnabled(_app.GlassIntensity) ? th.Accent : th.Muted),
                    (Hit.Pin, pin, _app.AlwaysOnTop ? FluentIcons.Pin : FluentIcons.PinUnpin, _app.AlwaysOnTop ? th.Accent : th.Muted),
                    (Hit.Close, close, FluentIcons.ChromeClose, th.Muted),
                })
                {
                    FillHot(g, rect, hit, S(5));
                    Txt(glyph, _fIcon, rect, color, TfCenter);
                }
            }
        }
        y += 18 + 6;

        // ---- Große Live-Zeit (lokal: jetzt − date_in − Pausen)
        {
            string time; Color c;
            if (stampedIn) { time = Format.Hms(st!.LiveNetMs(now)); c = onBreak ? th.Break : th.Text; }
            // ASCII-Bindestriche: En-Dash (–) wirkt unter GDI+-AntiAlias wie durchgestrichen/Punkte
            else { time = "-:--:--"; c = th.Faint; }
            var clockR = R(Pad, y, W - 2 * Pad, 44);
            if (g != null) _clockRect = clockR;
            Txt(time, _fTime, clockR, c, TfCenter);
        }
        y += 44;

        // ---- Schlanker Tagesfortschritt unter der Live-Zeit
        {
            int targetMin = _app.DailyTargetMinutes;
            var weekForToday = _app.CurrentWeekData();
            bool showProg = DailyProgress.ShowForToday(weekForToday, st, now);
            _progressTip = null;
            if (showProg)
            {
                var snap = DailyProgress.Compute(DailyProgress.TodayNetMs(weekForToday, st, now), targetMin);
                _progressTip = snap.Tooltip;
                float fill = (float)DailyProgress.DailyBarFill(snap.WorkedMs, targetMin);
                var track = R(Pad + 24, y + 2, W - 2 * Pad - 48, 6);
                if (g != null)
                {
                    _hits[Hit.Progress] = R(Pad, y, W - 2 * Pad, 12);
                    using var tb = new SolidBrush(th.ProgressTrack);
                    using var tp = RoundRect(track, S(3));
                    g.FillPath(tb, tp);
                    if (fill > 0.001f)
                    {
                        var fr = new Rectangle(track.X, track.Y, Math.Max(S(4), (int)Math.Round(track.Width * fill)), track.Height);
                        using var fb = new SolidBrush(snap.OverTarget ? th.Overtime : th.Accent);
                        using var fp = RoundRect(fr, S(3));
                        g.FillPath(fb, fp);
                    }
                }
                y += 12;
            }
            else if (g != null) _hits.Remove(Hit.Progress);
        }

        if (stampedIn && st!.Old)
        {
            Txt("Offene Buchung prüfen", _fSmall, R(Pad, y, W - 2 * Pad, 16), th.Warn, TfCenter);
            y += 16;
        }
        y += 6;

        // ---- Großer Button: ausgestempelt „Kommen“ (grün, volle Breite → öffnet Dialog);
        //      eingestempelt „Gehen“ (rot, 2/3) + „Pause“ bzw. während der Pause „Weiter“ (orange, 1/3)
        {
            var full = R(Pad, y, W - 2 * Pad, 48);
            bool split = stampedIn && !_app.NeedsSetup;
            int gap = 8;
            int inner = W - 2 * Pad - gap;
            int mainW = split ? (int)Math.Round(inner * 2.0 / 3.0) : W - 2 * Pad;
            var main = split ? R(Pad, y, mainW, 48) : full;
            var brk = R(Pad + mainW + gap, y, W - 2 * Pad - mainW - gap, 48);
            if (g != null)
            {
                _hits[Hit.Toggle] = main;
                if (split) _hits[Hit.Break] = brk; else _hits.Remove(Hit.Break);

                Color bgBase = _app.NeedsSetup ? th.Accent : stampedIn ? th.Stop : th.Go;
                Color bg = BtnFill(Hit.Toggle, bgBase);
                using (var b = new SolidBrush(bg))
                using (var p = RoundRect(main, S(12)))
                    g.FillPath(b, p);
                if (_app.BusyKind == "toggle")
                    Txt("Bitte warten …", _fButton, main, th.BtnText, TfCenter);
                else if (_app.NeedsSetup)
                    Txt("Anmelden", _fButton, main, th.AccentText, TfCenter);
                else
                {
                    // Glyphen wie in 1.2.6 (kein Fluent); Icon+Text als Gruppe zentriert
                    string glyph = stampedIn ? "■" : "▶";
                    string label = stampedIn ? "Gehen" : "Kommen";
                    DrawCenteredGlyphLabel(g, main, glyph, label, _fButton, th.BtnText);
                }

                if (split)
                {
                    Color pbBase = onBreak ? ColorTranslator.FromHtml("#d97706") : (th.Dark ? ColorTranslator.FromHtml("#475569") : ColorTranslator.FromHtml("#64748b"));
                    Color pb = BtnFill(Hit.Break, pbBase);
                    using (var b2 = new SolidBrush(pb))
                    using (var p2 = RoundRect(brk, S(12)))
                        g.FillPath(b2, p2);
                    if (_app.BusyKind == "break")
                        Txt("…", _fButtonSmall, brk, th.BtnText, TfCenter);
                    else
                    {
                        string glyph = onBreak ? "▶" : "❚❚";
                        string label = onBreak ? "Weiter" : "Pause";
                        DrawCenteredGlyphLabel(g, brk, glyph, label, _fButtonSmall, th.BtnText);
                    }
                }
            }
        }
        y += 48 + 4;

        // ---- Meldung (nach dem Stempeln) bzw. Offline/Fehler
        {
            string? msg = _app.Flash;
            Color c = _app.FlashWarn ? th.Warn : th.Muted;
            if (msg == null)
            {
                if (state.AuthFailed) { msg = "Anmeldung fehlgeschlagen – Zugangsdaten über das Tray-Menü ändern"; c = th.Warn; }
                else if (state.Error != null) { msg = state.Error; c = th.Warn; }
                else if (state.Offline) { msg = "Lupax nicht erreichbar" + (state.SavedAt is long sa ? " · Stand " + Format.Hm(DateTimeOffset.FromUnixTimeMilliseconds(sa)) : ""); c = th.Warn; }
                else if (_app.NeedsSetup) { msg = "Bitte mit deinem Lupax-Konto anmelden"; c = th.Muted; }
            }
            if (g != null)
            {
                bool cutMsg = msg != null && TextW(msg, _fSmall) > S(W - 2 * Pad);
                _msgFull = cutMsg ? msg : null;
                _msgWarn = c == th.Warn;
                if (msg != null) _hits[Hit.Msg] = R(Pad, y, W - 2 * Pad, 18); else _hits.Remove(Hit.Msg);
            }
            if (msg != null) Txt(msg, _fSmall, R(Pad, y, W - 2 * Pad, 18), c, TfCenter);
        }
        y += 18 + 6;

        // ---- Kompaktmodus: Kopf/Zeit/Buttons/Meldung; Kontostand + Woche ausblenden
        if (_app.CompactMode)
        {
            if (g != null)
            {
                _hits.Remove(Hit.Prev);
                _hits.Remove(Hit.Next);
                _hits.Remove(Hit.Today);
                _hits.Remove(Hit.Title);
                _titleFull = null;
            }
            y += 6;
            return y;
        }

        // ---- Trennlinie
        if (g != null) { using var lp = new Pen(th.Line, Math.Max(1, S(1))); g.DrawLine(lp, S(Pad), S(y), S(W - Pad), S(y)); }
        y += 1 + 10;

        // ---- Kontostand groß und zentriert (nur Vollansicht, gehört zur Wochenpartie)
        if (!string.IsNullOrEmpty(state.Overtime) && !_app.NeedsSetup)
        {
            Txt(state.Overtime, _fKonto, R(Pad, y, W - 2 * Pad, 28), th.Text, TfCenter);
            y += 28 + 6;
        }

        // ---- Wochenkopf: „KW 50 · 07.–13. Dez · 33:15 h“  [Heute] ◀ ▶
        int offset = _app.WeekOffset;
        var week = _app.Week;
        if (week != null && week.Key != Format.Ymd(Format.WeekMondayFor(offset, now))) week = null; // gehört zu einer anderen Woche
        var disp = week != null ? WeekLogic.WeekRows(week, st, now) : null;
        {
            // Fest: ◀ Heute ▶ rechts (Layout springt nicht). „Heute“ ist in der aktuellen Woche blass.
            int navW = 24, todayW = 46, gap = 2;
            var next = R(W - Pad - navW, y, navW, 24);
            var today = R(W - Pad - navW - gap - todayW, y + 1, todayW, 22);
            var prev = R(W - Pad - navW - gap - todayW - gap - navW, y, navW, 24);
            int right = W - Pad - navW - gap - todayW - gap - navW;
            if (g != null)
            {
                _hits[Hit.Today] = today;
                bool tEn = IsHitEnabled(Hit.Today);
                Color todayBg = _hover == Hit.Today && tEn ? th.Hover : (_down == Hit.Today && tEn ? Theme.Blend(th.Accent, th.Bg, 0.7f) : th.Bg);
                using var tb = new SolidBrush(CardFill(todayBg));
                using var tp = RoundRect(today, S(11));
                g.FillPath(tb, tp);
                using var pen = new Pen(tEn ? th.Line : Blend(th.Line, th.Bg, 0.5f));
                g.DrawPath(pen, tp);
                Txt("Heute", _fSmall, today, tEn ? th.Accent : Blend(th.Faint, th.Bg, 0.45f), TfCenter);
            }
            string title = disp != null ? disp.Title : WeekLogic.RangeTitle(Format.WeekMondayFor(offset, now));
            int titleW = right - Pad - 4;
            var titleFont = g != null && TextW(title, _fHead) > S(titleW) ? _fHeadSmall : _fHead;
            Txt(title, titleFont, R(Pad, y, titleW, 24), th.Text, TfLeft);
            if (g != null)
            {
                _titleFull = TextW(title, titleFont) > S(titleW) ? title : null;
                _hits[Hit.Title] = R(Pad, y, titleW, 24);
            }
            if (g != null)
            {
                _hits[Hit.Prev] = prev;
                _hits[Hit.Next] = next;
                foreach (var (hit, rect, glyph) in new[] { (Hit.Prev, prev, FluentIcons.ChevronLeft), (Hit.Next, next, FluentIcons.ChevronRight) })
                {
                    bool en = IsHitEnabled(hit);
                    if (en) FillHot(g, rect, hit, S(6));
                    Txt(glyph, _fNav, rect, en ? th.Muted : Blend(th.Faint, th.Bg, 0.45f), TfCenter);
                }
            }
        }
        y += 24 + 4;

        // ---- Tage Mo–So (heute: leicht hellerer Hintergrund + dünner Akzentstreifen; leere Wochenenden gedämpft)
        if (disp == null)
        {
            Txt(_app.WeekLoading ? "Lade Woche …" : "Wochenübersicht nicht verfügbar", _fSmall, R(Pad, y, W - 2 * Pad, RowH), th.Muted, TfLeft);
            y += RowH;
        }
        else
        {
            foreach (var r in disp.Rows)
            {
                if (g != null)
                {
                    var rowRect = R(Pad - 6, y, W - 2 * Pad + 12, RowH - 2);
                    bool weekendEmpty = r.Empty && (r.Label.StartsWith("Sa ", StringComparison.Ordinal) || r.Label.StartsWith("So ", StringComparison.Ordinal));
                    if (r.Today)
                    {
                        using var b = new SolidBrush(PanelFill(th.TodayBg));
                        using var p = RoundRect(rowRect, S(6));
                        g.FillPath(b, p);
                        using var stripe = new SolidBrush(th.TodayStripe);
                        g.FillRectangle(stripe, rowRect.X, rowRect.Y + S(3), S(3), rowRect.Height - S(6));
                    }
                    else if (weekendEmpty)
                    {
                        using var b = new SolidBrush(PanelFill(Blend(th.Bg, th.Faint, 0.08f)));
                        using var p = RoundRect(rowRect, S(6));
                        g.FillPath(b, p);
                    }

                    bool muted = r.Future || r.Empty;
                    var color = r.Today ? th.Text : (muted ? th.Faint : th.Muted);
                    var font = r.Today || r.Open ? _fRowBold : _fRow;
                    int ry = y, rh = RowH - 2;
                    Txt(r.Label, font, R(Pad + (r.Today ? 4 : 0), ry, 80, rh), r.Future || r.Empty ? th.Faint : th.Text, TfLeft);
                    Txt(r.Times, font, R(Pad + 80, ry, 96, rh), r.Empty ? th.Faint : color, TfRight);
                    Txt(r.Brk, _fSmall, R(Pad + 80 + 96 + 14, ry, 74, rh), r.Today ? th.Muted : th.Faint, TfLeft);
                    Txt(r.Dur, r.Empty ? _fRow : _fRowBold, R(W - Pad - 50, ry, 50, rh), r.Open ? th.Accent : (r.Empty || r.Future ? th.Faint : th.Text), TfRight);
                }
                y += RowH;
            }
        }
        y += 4;

        // ---- Fußzeile: Stand / Lädt
        {
            string left;
            if (_app.Refreshing || _app.WeekLoading) left = "Aktualisiere …";
            else if (_app.LastOk is DateTime lo) left = "Aktualisiert " + lo.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            else left = "";
            if (_app.WeekFromCache && week != null && !_app.WeekLoading && week.FetchedAt > 0)
                left += (left.Length > 0 ? " · " : "") + "Woche Stand " + Format.Hm(DateTimeOffset.FromUnixTimeMilliseconds(week.FetchedAt));
            Txt(left, _fSmall, R(Pad, y, W - 2 * Pad, 16), th.Faint, TfLeft);
        }
        y += 16 + 10;
        return y;
    }
}
