using Lupax.Core;

namespace LupaxDesktop;

/// <summary>
/// Kleines Glas-Design-Popup: Ein/Aus + Intensitäts-Slider (live).
/// Wird vom Kopf-Icon und vom Tray („Glas-Design…“) geöffnet.
/// </summary>
sealed class GlassPickerPopup : Form
{
    readonly Theme _th;
    readonly GlassIntensityPanel _panel;

    public GlassPickerPopup(Theme theme, int intensity, Action<int> apply, bool effectAvailable)
    {
        _th = theme;
        Text = "Glas-Design";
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
        int pad = S(12);
        int w = S(240);

        var title = new Label
        {
            Text = "Glas-Design",
            Font = new Font("Segoe UI Semibold", 10f),
            ForeColor = theme.Text,
            BackColor = Color.Transparent,
            AutoSize = true,
            Location = new Point(pad, pad),
        };
        Controls.Add(title);

        int y = pad + title.PreferredHeight + S(8);
        _panel = new GlassIntensityPanel(theme, intensity, apply, effectAvailable)
        {
            Location = new Point(pad, y),
            Width = w - 2 * pad,
        };
        Controls.Add(_panel);
        y += _panel.Height + pad;
        ClientSize = new Size(w, y);

        Deactivate += (_, _) => { if (DialogResult == DialogResult.None) { DialogResult = DialogResult.Cancel; Close(); } };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); } };
        Paint += (_, e) =>
        {
            using var pen = new Pen(_th.Line);
            e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
        };
    }

    /// <summary>Externe Änderung (z. B. parallel geöffneter Akzent-Dialog) übernehmen.</summary>
    public void SyncFrom(int intensity) => _panel.SyncFrom(intensity);
}

/// <summary>
/// Gemeinsames Ein/Aus + TrackBar für GlasIntensity – im Glas-Popup und unter den Akzentfarben.
/// </summary>
sealed class GlassIntensityPanel : Panel
{
    readonly Action<int> _apply;
    readonly CheckBox _on;
    readonly TrackBar _bar;
    readonly Label _pct;
    readonly Label? _hint;
    int _lastOn = 45;
    bool _syncing;

    public GlassIntensityPanel(Theme theme, int intensity, Action<int> apply, bool effectAvailable)
    {
        _apply = apply;
        intensity = GlassEffect.Clamp(intensity);
        if (intensity > 0) _lastOn = intensity;

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        BackColor = Color.Transparent;
        Width = S(216);

        _on = new CheckBox
        {
            Text = "Glas-Design",
            AutoSize = true,
            Checked = GlassEffect.IsEnabled(intensity),
            ForeColor = theme.Text,
            BackColor = Color.Transparent,
            Enabled = effectAvailable,
            Location = new Point(0, 0),
            Cursor = Cursors.Hand,
        };
        Controls.Add(_on);

        int y = _on.GetPreferredSize(Size.Empty).Height + S(4);
        _pct = new Label
        {
            AutoSize = true,
            ForeColor = theme.Muted,
            BackColor = Color.Transparent,
            Text = GlassEffect.PercentLabel(intensity),
            Location = new Point(Width - S(48), y + S(2)),
        };
        Controls.Add(_pct);

        _bar = new TrackBar
        {
            Minimum = GlassEffect.MinIntensity,
            Maximum = GlassEffect.MaxIntensity,
            TickStyle = TickStyle.None,
            AutoSize = false,
            Width = Width - S(52),
            Height = S(28),
            Location = new Point(0, y),
            Value = intensity,
            Enabled = effectAvailable,
            Cursor = Cursors.Hand,
        };
        _on.CheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            if (_on.Checked)
            {
                int v = _bar.Value > 0 ? _bar.Value : _lastOn;
                if (v <= 0) v = 45;
                _syncing = true;
                _bar.Value = v;
                _syncing = false;
                Push(v);
            }
            else Push(0);
        };
        _bar.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            int v = _bar.Value;
            _pct.Text = GlassEffect.PercentLabel(v);
            _syncing = true;
            _on.Checked = v > 0;
            _syncing = false;
            if (v > 0) _lastOn = v;
            Push(v);
        };
        Controls.Add(_bar);
        y += _bar.Height + S(2);

        // Labels ans rechte Ende koppeln, wenn Breite gesetzt wird
        Resize += (_, _) =>
        {
            _bar.Width = Math.Max(S(80), Width - S(52));
            _pct.Left = Width - _pct.PreferredWidth;
        };

        if (!effectAvailable)
        {
            _hint = new Label
            {
                Text = "Unter diesem System nicht verfügbar\n(Transparenzeffekte aus oder API fehlt).",
                ForeColor = theme.Muted,
                BackColor = Color.Transparent,
                AutoSize = true,
                MaximumSize = new Size(Width, 0),
                Location = new Point(0, y),
            };
            Controls.Add(_hint);
            y += _hint.PreferredHeight + S(2);
        }

        Height = y;
    }

    void Push(int intensity) => _apply(GlassEffect.Clamp(intensity));

    public void SyncFrom(int intensity)
    {
        intensity = GlassEffect.Clamp(intensity);
        if (intensity > 0) _lastOn = intensity;
        _syncing = true;
        _bar.Value = intensity;
        _on.Checked = intensity > 0;
        _pct.Text = GlassEffect.PercentLabel(intensity);
        _syncing = false;
    }
}
