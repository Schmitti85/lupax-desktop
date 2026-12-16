using Lupax.Core;

namespace LupaxDesktop;

/// <summary>
/// Glas-Design: Zeile mit Label + Toggle rechts, darunter Akzent-Slider und Prozent.
/// </summary>
sealed class GlassIntensityPanel : Panel
{
    readonly Action<int> _apply;
    readonly Theme _th;
    readonly FluentToggle _toggle;
    readonly FluentSlider _slider;
    readonly Label _pct;
    readonly Label? _hint;
    int _lastOn = 45;
    bool _syncing;

    public GlassIntensityPanel(Theme theme, int intensity, Action<int> apply, bool effectAvailable)
    {
        _apply = apply;
        _th = theme;
        intensity = GlassEffect.Clamp(intensity);
        if (intensity > 0) _lastOn = intensity;

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        BackColor = Color.Transparent;
        Width = S(216);

        var head = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(Width, S(24)),
            BackColor = Color.Transparent,
        };
        var title = new Label
        {
            Text = "Glas-Design",
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 9.5f),
            ForeColor = theme.Text,
            BackColor = Color.Transparent,
            Location = new Point(0, S(2)),
        };
        _toggle = new FluentToggle(theme, GlassEffect.IsEnabled(intensity) && effectAvailable)
        {
            Enabled = effectAvailable,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        head.Controls.Add(title);
        head.Controls.Add(_toggle);
        head.Resize += (_, _) =>
        {
            _toggle.Left = head.Width - _toggle.Width;
            _toggle.Top = Math.Max(0, (head.Height - _toggle.Height) / 2);
        };
        Controls.Add(head);
        // Layout einmal anstoßen
        _toggle.Left = head.Width - _toggle.Width;
        _toggle.Top = Math.Max(0, (head.Height - _toggle.Height) / 2);

        int y = head.Bottom + S(8);
        _pct = new Label
        {
            AutoSize = true,
            ForeColor = theme.Muted,
            BackColor = Color.Transparent,
            Text = GlassEffect.PercentLabel(intensity),
            Font = new Font("Segoe UI", 9f),
        };
        Controls.Add(_pct);

        _slider = new FluentSlider(theme, GlassEffect.MinIntensity, GlassEffect.MaxIntensity, intensity)
        {
            Location = new Point(0, y),
            Width = Math.Max(S(80), Width - S(48)),
            Height = S(28),
            Enabled = effectAvailable && GlassEffect.IsEnabled(intensity),
        };
        _pct.Location = new Point(Width - S(40), y + S(4));
        Controls.Add(_slider);
        y += _slider.Height + S(2);

        void SyncEnabled()
        {
            bool on = _toggle.Checked && effectAvailable;
            _slider.Enabled = on;
            _pct.ForeColor = on ? theme.Muted : theme.Faint;
            _pct.Invalidate();
        }

        _toggle.CheckedChanged += (_, _) =>
        {
            if (_syncing) return;
            if (_toggle.Checked)
            {
                int v = _slider.Value > 0 ? _slider.Value : _lastOn;
                if (v <= 0) v = 45;
                _syncing = true;
                _slider.Value = v;
                _syncing = false;
                SyncEnabled();
                Push(v);
            }
            else
            {
                SyncEnabled();
                Push(0);
            }
        };
        _slider.ValueChanged += (_, _) =>
        {
            if (_syncing) return;
            int v = _slider.Value;
            _pct.Text = GlassEffect.PercentLabel(v);
            LayoutPct();
            _syncing = true;
            _toggle.Checked = v > 0;
            _syncing = false;
            if (v > 0) _lastOn = v;
            SyncEnabled();
            Push(v);
        };

        void LayoutPct()
        {
            _pct.Left = Width - _pct.PreferredWidth;
            _slider.Width = Math.Max(S(80), _pct.Left - S(8));
        }

        Resize += (_, _) =>
        {
            head.Width = Width;
            LayoutPct();
        };
        LayoutPct();
        SyncEnabled();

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
        _slider.Value = intensity;
        _toggle.Checked = intensity > 0;
        _pct.Text = GlassEffect.PercentLabel(intensity);
        _slider.Enabled = intensity > 0 && _toggle.Enabled;
        _pct.ForeColor = _slider.Enabled ? _th.Muted : _th.Faint;
        _syncing = false;
    }
}
