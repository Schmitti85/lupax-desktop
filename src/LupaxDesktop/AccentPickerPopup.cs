using System.Drawing.Drawing2D;
using Lupax.Core;

namespace LupaxDesktop;

/// <summary>
/// Kleines Akzentfarben-Popup: Preset-Raster, Windows-Akzent, eigene Farbe (ColorDialog).
/// </summary>
sealed class AccentPickerPopup : Form
{
    readonly Theme _th;
    readonly string? _currentHex; // null = Windows
    readonly Action<string?> _apply;
    readonly Func<List<string>> _getCustoms;
    readonly Action<List<string>> _saveCustoms;
    readonly GlassIntensityPanel? _glass;

    public AccentPickerPopup(
        Theme theme,
        string? currentHex,
        Action<string?> apply,
        Func<List<string>> getCustoms,
        Action<List<string>> saveCustoms,
        int glassIntensity = 0,
        Action<int>? applyGlass = null,
        bool glassAvailable = true)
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
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        int pad = S(12), sw = S(28), gap = S(6), cols = 4;
        int rows = (int)Math.Ceiling(AccentColors.Presets.Length / (double)cols);
        int gridW = cols * sw + (cols - 1) * gap;
        int gridH = rows * sw + (rows - 1) * gap;
        int btnH = S(28);
        int w = pad * 2 + Math.Max(gridW, S(220));
        int y = pad;

        var title = new Label
        {
            Text = "Akzentfarbe",
            Font = new Font("Segoe UI Semibold", 10f),
            ForeColor = theme.Text,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(pad, y),
        };
        Controls.Add(title);
        y += title.PreferredHeight + S(8);

        // Preset-Swatches
        var grid = new Panel { Location = new Point(pad, y), Size = new Size(gridW, gridH), BackColor = Color.Transparent };
        for (int i = 0; i < AccentColors.Presets.Length; i++)
        {
            var (name, hex) = AccentColors.Presets[i];
            int col = i % cols, row = i / cols;
            var c = ColorTranslator.FromHtml(hex);
            bool selected = string.Equals(_currentHex, hex, StringComparison.OrdinalIgnoreCase);
            var btn = new SwatchButton(c, selected, theme)
            {
                Location = new Point(col * (sw + gap), row * (sw + gap)),
                Size = new Size(sw, sw),
                Tag = hex,
                Cursor = Cursors.Hand,
            };
            var tip = new ToolTip();
            tip.SetToolTip(btn, name + " (" + hex + ")");
            string captured = hex;
            btn.Click += (_, _) => { _apply(captured); DialogResult = DialogResult.OK; Close(); };
            grid.Controls.Add(btn);
        }
        Controls.Add(grid);
        y += gridH + S(10);

        var winBtn = MakeRowButton("Windows-Akzentfarbe", _currentHex == null, pad, y, w - 2 * pad, btnH);
        winBtn.Click += (_, _) => { _apply(null); DialogResult = DialogResult.OK; Close(); };
        Controls.Add(winBtn);
        y += btnH + S(4);

        var customBtn = MakeRowButton("Eigene Farbe …", false, pad, y, w - 2 * pad, btnH);
        customBtn.Click += (_, _) => PickCustom();
        Controls.Add(customBtn);
        y += btnH + S(10);

        // Glas-Design unter den Farben (dieselbe GlassIntensity-Einstellung)
        if (applyGlass != null)
        {
            Controls.Add(new Panel
            {
                Location = new Point(pad, y),
                Size = new Size(w - 2 * pad, 1),
                BackColor = theme.Line,
            });
            y += S(10);
            var glassTitle = new Label
            {
                Text = "Glas-Design",
                Font = new Font("Segoe UI Semibold", 9.5f),
                ForeColor = theme.Text,
                BackColor = Color.Transparent,
                AutoSize = true,
                Location = new Point(pad, y),
            };
            Controls.Add(glassTitle);
            y += glassTitle.PreferredHeight + S(4);
            _glass = new GlassIntensityPanel(theme, glassIntensity, applyGlass, glassAvailable)
            {
                Location = new Point(pad, y),
                Width = w - 2 * pad,
            };
            Controls.Add(_glass);
            y += _glass.Height + pad;
        }
        else y += pad;

        ClientSize = new Size(w, y);
        Deactivate += (_, _) => { if (DialogResult == DialogResult.None) { DialogResult = DialogResult.Cancel; Close(); } };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };

        // Rahmen
        Paint += (_, e) =>
        {
            using var pen = new Pen(_th.Line);
            e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        };
    }

    public void SyncGlass(int intensity) => _glass?.SyncFrom(intensity);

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

    /// <summary>Runde Farbfläche mit optionalem Haken bei Auswahl.</summary>
    sealed class SwatchButton : Control
    {
        readonly Color _fill;
        readonly bool _selected;
        readonly Theme _th;
        bool _hover;

        public SwatchButton(Color fill, bool selected, Theme th)
        {
            _fill = fill;
            _selected = selected;
            _th = th;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var b = new SolidBrush(_fill))
            using (var path = RoundRect(r, Math.Max(3, Width / 5)))
                g.FillPath(b, path);
            if (_selected || _hover)
            {
                using var pen = new Pen(_selected ? _th.Text : _th.Muted, _selected ? 2f : 1.5f);
                using var path = RoundRect(r, Math.Max(3, Width / 5));
                g.DrawPath(pen, path);
            }
            if (_selected)
            {
                // Häkchen in Kontrastfarbe
                var tick = AccentColors.UseDarkTextOn(_fill.R, _fill.G, _fill.B) ? Color.Black : Color.White;
                using var f = new Font("Segoe UI", Math.Max(8f, Width * 0.42f), FontStyle.Bold, GraphicsUnit.Pixel);
                TextRenderer.DrawText(g, "✓", f, ClientRectangle, tick,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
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
    }
}
