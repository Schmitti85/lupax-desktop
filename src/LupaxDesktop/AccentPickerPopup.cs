using System.Drawing.Drawing2D;
using Lupax.Core;

namespace LupaxDesktop;

/// <summary>
/// Kleines Akzentfarben-Popup: Preset-Raster, Windows-Akzent, eigene Farbe (ColorDialog).
/// Swatches werden auf dem Popup selbst gezeichnet (kein Kind-Control → keine eckigen Fransen).
/// Schließen: ✕, Esc, Akzent-Icon-Toggle, Klick ins Mini-Fenster / außerhalb.
/// </summary>
sealed class AccentPickerPopup : Form
{
    readonly Theme _th;
    readonly string? _currentHex; // null = Windows
    readonly Action<string?> _apply;
    readonly Func<List<string>> _getCustoms;
    readonly Action<List<string>> _saveCustoms;
    readonly ToolTip _tip = new() { InitialDelay = 400, AutoPopDelay = 6000 };
    readonly List<SwatchHit> _swatches = new();
    readonly Rectangle _gridBounds;
    int _hoverIndex = -1;
    bool _suppressDeactivateClose;
    bool _firstPaintDone;

    /// <summary>Mindestens einmal OnPaint nach Show – für Preview-Screenshots.</summary>
    public bool FirstPaintDone => _firstPaintDone;

    public AccentPickerPopup(
        Theme theme,
        string? currentHex,
        Action<string?> apply,
        Func<List<string>> getCustoms,
        Action<List<string>> saveCustoms)
    {
        _th = theme;
        _currentHex = AccentColors.Normalize(currentHex);
        _apply = apply;
        _getCustoms = getCustoms;
        _saveCustoms = saveCustoms;

        Text = "Akzentfarbe";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        BackColor = theme.Bg;
        Font = new Font("Segoe UI", 9f);
        DoubleBuffered = true;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        int pad = S(12), sw = S(28), gap = S(6), cols = 4;
        int rows = (int)Math.Ceiling(AccentColors.Presets.Length / (double)cols);
        int gridW = cols * sw + (cols - 1) * gap;
        int gridH = rows * sw + (rows - 1) * gap;
        int btnH = S(28);
        int closeSz = S(22);
        int w = pad * 2 + Math.Max(gridW, S(220));
        int y = pad;

        var title = new Label
        {
            Text = "Akzentfarbe",
            Font = new Font("Segoe UI Semibold", 10f),
            ForeColor = theme.Text,
            BackColor = theme.Bg,
            AutoSize = true,
            Location = new Point(pad, y + Math.Max(0, (closeSz - S(16)) / 2)),
        };
        Controls.Add(title);

        var closeBtn = new FluentHeaderCloseButton(theme)
        {
            Size = new Size(closeSz, closeSz),
            Location = new Point(w - pad - closeSz, y),
            TabStop = false,
        };
        closeBtn.Click += (_, _) => Dismiss();
        Controls.Add(closeBtn);
        y += closeSz + S(8);

        // Swatch-Hitboxen (Zeichnung nur in OnPaint auf dem Popup)
        _gridBounds = new Rectangle(pad, y, gridW, gridH);
        for (int i = 0; i < AccentColors.Presets.Length; i++)
        {
            var (name, hex) = AccentColors.Presets[i];
            int col = i % cols, row = i / cols;
            var bounds = new Rectangle(pad + col * (sw + gap), y + row * (sw + gap), sw, sw);
            _swatches.Add(new SwatchHit(bounds, ColorTranslator.FromHtml(hex), hex, name));
        }
        y += gridH + S(10);

        var winBtn = MakeRowButton("Windows-Akzentfarbe", _currentHex == null, pad, y, w - 2 * pad, btnH);
        winBtn.Click += (_, _) => { _apply(null); DialogResult = DialogResult.OK; Close(); };
        Controls.Add(winBtn);
        y += btnH + S(4);

        var customBtn = MakeRowButton("Eigene Farbe …", false, pad, y, w - 2 * pad, btnH);
        customBtn.Click += (_, _) => PickCustom();
        Controls.Add(customBtn);
        y += btnH + pad;

        ClientSize = new Size(w, y);
        Deactivate += (_, _) =>
        {
            if (_suppressDeactivateClose) return;
            if (DialogResult == DialogResult.None) Dismiss();
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { Dismiss(); e.Handled = true; }
        };
    }

    public void Dismiss()
    {
        if (IsDisposed) return;
        if (DialogResult == DialogResult.None) DialogResult = DialogResult.Cancel;
        Close();
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentDraw.Prepare(g);
        using (var bg = new SolidBrush(_th.Bg))
            g.FillRectangle(bg, ClientRectangle);

        float dpi = DeviceDpi / 96f;
        for (int i = 0; i < _swatches.Count; i++)
        {
            var s = _swatches[i];
            bool selected = string.Equals(_currentHex, s.Hex, StringComparison.OrdinalIgnoreCase);
            bool hover = i == _hoverIndex;
            PaintSwatch(g, s.Bounds, s.Fill, selected, hover, dpi);
        }

        using (var pen = new Pen(_th.Line))
            g.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);

        _firstPaintDone = true;
    }

    /// <summary>Runde Swatch inkl. Popup-Hintergrund in den Ecken; Ring DPI-skaliert.</summary>
    void PaintSwatch(Graphics g, Rectangle bounds, Color fill, bool selected, bool hover, float dpi)
    {
        // Ecken = Popup-Hintergrund (bereits gefüllt); nur der RoundRect trägt Farbe
        float penW = Math.Max(1f, (selected ? 2f : 1.5f) * dpi);
        float pad = penW * 0.5f + 0.5f;
        var r = new RectangleF(
            bounds.X + pad,
            bounds.Y + pad,
            Math.Max(1f, bounds.Width - pad * 2f),
            Math.Max(1f, bounds.Height - pad * 2f));
        float rad = Math.Min(r.Width, r.Height) / 2f; // Pill/Kreis-ähnlich, sauber AA
        FluentDraw.FillRound(g, r, rad, fill);
        if (selected || hover)
        {
            Color stroke = selected ? _th.Text : _th.Muted;
            FluentDraw.StrokeRound(g, r, rad, stroke, penW);
        }
        if (selected)
        {
            var tick = AccentColors.UseDarkTextOn(fill.R, fill.G, fill.B) ? Color.Black : Color.White;
            using var f = new Font("Segoe UI", Math.Max(8f, bounds.Width * 0.42f), FontStyle.Bold, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, "✓", f, bounds, tick,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }

    int HitSwatch(Point p)
    {
        for (int i = 0; i < _swatches.Count; i++)
            if (_swatches[i].Bounds.Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int i = HitSwatch(e.Location);
        if (i != _hoverIndex)
        {
            _hoverIndex = i;
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
            if (i >= 0)
            {
                var s = _swatches[i];
                _tip.SetToolTip(this, s.Name + " (" + s.Hex + ")");
            }
            else _tip.SetToolTip(this, null);
            Invalidate(_gridBounds);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex >= 0)
        {
            _hoverIndex = -1;
            Cursor = Cursors.Default;
            _tip.SetToolTip(this, null);
            Invalidate(_gridBounds);
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        int i = HitSwatch(e.Location);
        if (i < 0) return;
        _apply(_swatches[i].Hex);
        DialogResult = DialogResult.OK;
        Close();
    }

    Button MakeRowButton(string text, bool selected, int x, int y, int w, int h)
    {
        var b = new Button
        {
            Text = (selected ? "●  " : "    ") + text,
            FlatStyle = FlatStyle.Flat,
            Location = new Point(x, y),
            Size = new Size(w, h),
            TextAlign = ContentAlignment.MiddleLeft,
            BackColor = selected ? _th.Hover : _th.Bg,
            ForeColor = _th.Text,
            Cursor = Cursors.Hand,
            Padding = new Padding(4, 0, 0, 0),
        };
        b.FlatAppearance.BorderColor = _th.Line;
        b.FlatAppearance.MouseOverBackColor = _th.Hover;
        b.FlatAppearance.BorderSize = 1;
        return b;
    }

    void PickCustom()
    {
        _suppressDeactivateClose = true;
        try
        {
            using var dlg = new ColorDialog
            {
                FullOpen = true,
                SolidColorOnly = true,
                Color = Theme.ResolveAccent(_currentHex),
                CustomColors = AccentColors.ToColorDialogCustoms(_getCustoms()),
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            var hex = AccentColors.ToHex(dlg.Color.R, dlg.Color.G, dlg.Color.B);
            var customs = AccentColors.FromColorDialogCustoms(dlg.CustomColors);
            if (!customs.Contains(hex, StringComparer.OrdinalIgnoreCase)) customs.Insert(0, hex);
            _saveCustoms(customs);
            _apply(hex);
            DialogResult = DialogResult.OK;
            Close();
        }
        finally { _suppressDeactivateClose = false; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }

    sealed record SwatchHit(Rectangle Bounds, Color Fill, string Hex, string Name);

    /// <summary>Fluent ✕ wie im Mini-Fenster-Kopf (E711), Hover-Hintergrund, DPI über Control-Größe.</summary>
    sealed class FluentHeaderCloseButton : Control
    {
        readonly Theme _th;
        bool _hover, _down;

        public FluentHeaderCloseButton(Theme th)
        {
            _th = th;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            BackColor = th.Bg;
            Cursor = Cursors.Hand;
            TabStop = false;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            FluentDraw.Prepare(g);
            FluentDraw.FillParentBg(g, this);
            if (_hover || _down)
            {
                Color fill = _down ? Theme.Blend(_th.Accent, _th.Bg, 0.55f) : _th.Hover;
                float rad = FluentDraw.Ui(this, 5f);
                var r = new RectangleF(0, 0, Width - 0.5f, Height - 0.5f);
                FluentDraw.FillRound(g, r, rad, fill);
            }
            float fontPx = Math.Max(FluentDraw.Ui(this, 11f), Height * 0.5f);
            using var font = new Font(FluentIcons.FontFamily, fontPx, FontStyle.Regular, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, FluentIcons.ChromeClose, font, ClientRectangle, _th.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        }
    }
}
