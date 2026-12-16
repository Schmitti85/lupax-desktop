using Lupax.Core;

namespace LupaxDesktop;

/// <summary>
/// Gemeinsames Ein/Aus + TrackBar für GlassIntensity – eingebettet unter den Akzentfarben.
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
