using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Lupax.Core;

namespace LupaxDesktop;

/// <summary>Gemeinsame Fluent-Steuerelemente für Dialoge und Popups (Hell/Dunkel, Akzent).</summary>
static class FluentDraw
{
    public static GraphicsPath RoundRect(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        if (r.Width < d || r.Height < d)
        {
            p.AddRectangle(r);
            return p;
        }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, Rectangle r, int radius, Color fill)
    {
        using var b = new SolidBrush(fill);
        using var path = RoundRect(r, radius);
        g.FillPath(b, path);
    }

    public static void StrokeRound(Graphics g, Rectangle r, int radius, Color stroke, float width = 1f)
    {
        using var pen = new Pen(stroke, width);
        using var path = RoundRect(r, radius);
        g.DrawPath(pen, path);
    }
}

/// <summary>Win11-artiger Toggle (Pill + Knob), Akzent wenn an.</summary>
sealed class FluentToggle : Control
{
    readonly Theme _th;
    bool _on, _hover;
    float _knobT; // 0 = aus, 1 = an
    System.Windows.Forms.Timer? _anim;

    public bool Checked
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            StartAnim();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? CheckedChanged;

    public FluentToggle(Theme th, bool on)
    {
        _th = th;
        _on = on;
        _knobT = on ? 1f : 0f;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        TabStop = true;
        Cursor = Cursors.Hand;
        Size = new Size(40, 22);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _anim?.Stop(); _anim?.Dispose(); }
        base.Dispose(disposing);
    }

    void StartAnim()
    {
        _anim ??= new System.Windows.Forms.Timer { Interval = 15 };
        _anim.Tick -= OnAnim;
        _anim.Tick += OnAnim;
        _anim.Start();
    }

    void OnAnim(object? sender, EventArgs e)
    {
        float target = _on ? 1f : 0f;
        _knobT += (target - _knobT) * 0.35f;
        if (Math.Abs(_knobT - target) < 0.02f) { _knobT = target; _anim?.Stop(); }
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnClick(EventArgs e) { base.OnClick(e); if (Enabled) Checked = !Checked; }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        if (e.KeyCode is Keys.Space or Keys.Enter) { Checked = !Checked; e.Handled = true; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? _th.Bg);
        float dpi = DeviceDpi / 96f;
        int h = Math.Max(18, (int)Math.Round(20 * dpi));
        int w = Math.Max(34, (int)Math.Round(40 * dpi));
        if (Width != w || Height != h) Size = new Size(w, h);
        var track = new Rectangle(0, Math.Max(0, (Height - h) / 2), w - 1, h - 1);
        Color onFill = Enabled ? _th.Accent : Theme.Blend(_th.Accent, _th.Bg, 0.55f);
        Color offFill = Enabled
            ? (_th.Dark ? Color.FromArgb(70, 80, 100) : Color.FromArgb(200, 210, 220))
            : Theme.Blend(_th.Line, _th.Bg, 0.4f);
        Color fill = Theme.Blend(offFill, onFill, _knobT);
        if (_hover && Enabled) fill = ControlPaint.Light(fill, 0.08f);
        FluentDraw.FillRound(g, track, track.Height / 2, fill);

        int knob = track.Height - 4;
        float travel = track.Width - knob - 4;
        float kx = track.X + 2 + travel * _knobT;
        var kr = new RectangleF(kx, track.Y + 2, knob, knob);
        using var kb = new SolidBrush(Enabled ? Color.White : Theme.Blend(Color.White, _th.Bg, 0.35f));
        g.FillEllipse(kb, kr);
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(_th.Accent, 1.5f) { DashStyle = DashStyle.Dot };
            g.DrawEllipse(pen, Rectangle.Inflate(Rectangle.Round(kr), 1, 1));
        }
    }
}

/// <summary>Dünner Akzent-Slider (0–100), ohne WinForms-TrackBar-Weißfläche.</summary>
sealed class FluentSlider : Control
{
    readonly Theme _th;
    int _min, _max, _value;
    bool _hover, _drag, _thumbHover;

    public int Minimum { get => _min; set { _min = value; Invalidate(); } }
    public int Maximum { get => _max; set { _max = Math.Max(_min, value); Invalidate(); } }
    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, _min, _max);
            if (v == _value) return;
            _value = v;
            ValueChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    public event EventHandler? ValueChanged;

    public FluentSlider(Theme th, int min, int max, int value)
    {
        _th = th;
        _min = min;
        _max = max;
        _value = Math.Clamp(value, min, max);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        TabStop = true;
        Cursor = Cursors.Hand;
        Height = 28;
    }

    float Dpi => DeviceDpi / 96f;
    int S(int v) => (int)Math.Round(v * Dpi);

    Rectangle TrackRect
    {
        get
        {
            int padX = S(7), padY = (Height - S(4)) / 2;
            return new Rectangle(padX, padY, Math.Max(1, Width - padX * 2), S(4));
        }
    }

    float ThumbX
    {
        get
        {
            var t = TrackRect;
            if (_max <= _min) return t.X;
            float f = (_value - _min) / (float)(_max - _min);
            return t.X + f * t.Width;
        }
    }

    Rectangle ThumbRect
    {
        get
        {
            int d = S(14);
            int x = (int)Math.Round(ThumbX - d / 2f);
            return new Rectangle(x, (Height - d) / 2, d, d);
        }
    }

    void SetFromX(int x)
    {
        var t = TrackRect;
        float f = t.Width <= 0 ? 0 : Math.Clamp((x - t.X) / (float)t.Width, 0, 1);
        Value = _min + (int)Math.Round(f * (_max - _min));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left) return;
        Focus();
        _drag = true;
        SetFromX(e.X);
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag) SetFromX(e.X);
        bool th = ThumbRect.Contains(e.Location);
        if (th != _thumbHover) { _thumbHover = th; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        _drag = false;
        Capture = false;
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _thumbHover = false; Invalidate(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (!Enabled) return;
        int step = ModifierKeys.HasFlag(Keys.Control) ? 10 : 1;
        Value = _value + (e.Delta > 0 ? step : -step);
        ((HandledMouseEventArgs)e).Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        switch (e.KeyCode)
        {
            case Keys.Left:
            case Keys.Down: Value = _value - 1; e.Handled = true; break;
            case Keys.Right:
            case Keys.Up: Value = _value + 1; e.Handled = true; break;
            case Keys.PageDown: Value = _value - 10; e.Handled = true; break;
            case Keys.PageUp: Value = _value + 10; e.Handled = true; break;
            case Keys.Home: Value = _min; e.Handled = true; break;
            case Keys.End: Value = _max; e.Handled = true; break;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Parent?.BackColor ?? _th.Bg);
        var track = TrackRect;
        Color trackBg = Enabled
            ? (_th.Dark ? Color.FromArgb(55, 65, 85) : Color.FromArgb(226, 232, 240))
            : Theme.Blend(_th.Line, _th.Bg, 0.5f);
        FluentDraw.FillRound(g, track, track.Height / 2, trackBg);

        if (_max > _min && _value > _min)
        {
            float f = (_value - _min) / (float)(_max - _min);
            var fill = new Rectangle(track.X, track.Y, Math.Max(track.Height, (int)Math.Round(track.Width * f)), track.Height);
            Color accent = Enabled ? _th.Accent : Theme.Blend(_th.Accent, _th.Bg, 0.5f);
            FluentDraw.FillRound(g, fill, track.Height / 2, accent);
        }

        var thumb = ThumbRect;
        Color thumbFill = Enabled ? (_th.Dark ? Color.White : Color.White) : Theme.Blend(Color.White, _th.Bg, 0.4f);
        Color ring = Enabled ? _th.Accent : _th.Muted;
        if ((_hover || _thumbHover || _drag) && Enabled)
            thumbFill = ControlPaint.Light(_th.Accent, 0.55f);
        using (var b = new SolidBrush(thumbFill))
            g.FillEllipse(b, thumb);
        using (var pen = new Pen(ring, _drag || _thumbHover ? 2.2f : 1.6f))
            g.DrawEllipse(pen, thumb);
        if (Focused && ShowFocusCues && Enabled)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(thumb, 3, 3));
    }
}

/// <summary>Primär- (Akzent) oder Sekundär-Button im Fluent-Look.</summary>
sealed class FluentButton : Control, IButtonControl
{
    readonly Theme _th;
    readonly bool _primary;
    bool _hover, _down;
    DialogResult _dialogResult;

    public DialogResult DialogResult { get => _dialogResult; set => _dialogResult = value; }
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => base.Text ?? "";
        set { base.Text = value ?? ""; Invalidate(); }
    }

    public FluentButton(Theme th, string text, bool primary)
    {
        _th = th;
        _primary = primary;
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Size = new Size(100, 32);
        Font = new Font("Segoe UI Semibold", 9.5f);
    }

    public void NotifyDefault(bool value) { }
    public void PerformClick() { if (CanSelect) OnClick(EventArgs.Empty); }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Space or Keys.Enter) { PerformClick(); e.Handled = true; }
    }

    protected override void OnClick(EventArgs e)
    {
        var f = FindForm();
        if (f != null && _dialogResult != DialogResult.None) f.DialogResult = _dialogResult;
        base.OnClick(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Math.Max(6, Height / 4);
        Color bg, fg, border;
        if (_primary)
        {
            bg = !Enabled ? Theme.Blend(_th.Accent, _th.Bg, 0.55f)
                : _down ? _th.AccentPressed : _hover ? _th.AccentHover : _th.Accent;
            fg = _th.AccentText;
            border = bg;
        }
        else
        {
            bg = !Enabled ? _th.Bg
                : _down ? Theme.Blend(_th.Hover, _th.Bg, 0.3f)
                : _hover ? _th.Hover : _th.Bg;
            fg = Enabled ? _th.Text : _th.Faint;
            border = _th.Line;
        }
        FluentDraw.FillRound(g, r, rad, bg);
        FluentDraw.StrokeRound(g, r, rad, border);
        TextRenderer.DrawText(g, Text, Font, r, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(r, -3, -3));
    }
}

/// <summary>Kleine Chip-Schaltfläche (z. B. „Jetzt“, „−15 min“).</summary>
sealed class FluentChip : Control
{
    readonly Theme _th;
    bool _hover, _down;

    public FluentChip(Theme th, string text)
    {
        _th = th;
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 8.5f);
        Size = new Size(64, 24);
        TabStop = false;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        Color bg = _down ? Theme.Blend(_th.Accent, _th.Bg, 0.75f) : _hover ? _th.Hover : (_th.Dark ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249));
        FluentDraw.FillRound(g, r, Height / 2, bg);
        FluentDraw.StrokeRound(g, r, Height / 2, _hover || _down ? _th.Accent : _th.Line);
        TextRenderer.DrawText(g, Text, Font, r, _th.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }
}

/// <summary>HH : MM Zeitfeld mit Tastatur, Mausrad und optionalen ▲▼.</summary>
sealed class FluentTimeEdit : Control
{
    readonly Theme _th;
    int _hour, _minute;
    int _focusPart; // 0 = hour, 1 = minute
    bool _hover, _focused;
    string _buf = "";

    public int Hour { get => _hour; set { _hour = Math.Clamp(value, 0, 23); Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); } }
    public int Minute { get => _minute; set { _minute = Math.Clamp(value, 0, 59); Invalidate(); ValueChanged?.Invoke(this, EventArgs.Empty); } }
    public event EventHandler? ValueChanged;

    public FluentTimeEdit(Theme th, int hour, int minute)
    {
        _th = th;
        _hour = Math.Clamp(hour, 0, 23);
        _minute = Math.Clamp(minute, 0, 59);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        Font = new Font("Segoe UI Semibold", 16f);
        Size = new Size(140, 40);
        Cursor = Cursors.IBeam;
    }

    public void SetTime(int hour, int minute)
    {
        _hour = Math.Clamp(hour, 0, 23);
        _minute = Math.Clamp(minute, 0, 59);
        _buf = "";
        Invalidate();
        ValueChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _focused = true; Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _focused = false; CommitBuf(); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        CommitBuf();
        _focusPart = e.X < Width / 2 ? 0 : 1;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        CommitBuf();
        int d = e.Delta > 0 ? 1 : -1;
        if (_focusPart == 0) Hour = (_hour + d + 24) % 24;
        else Minute = (_minute + d + 60) % 60;
        if (e is HandledMouseEventArgs he) he.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.Left:
                CommitBuf(); _focusPart = 0; Invalidate(); e.Handled = true; break;
            case Keys.Right:
            case Keys.OemPeriod:
            case Keys.Oemcomma:
            case Keys.Tab when !e.Shift:
                if (_focusPart == 0) { CommitBuf(); _focusPart = 1; Invalidate(); e.Handled = true; }
                break;
            case Keys.Up:
                CommitBuf();
                if (_focusPart == 0) Hour = (_hour + 1) % 24; else Minute = (_minute + 1) % 60;
                e.Handled = true; break;
            case Keys.Down:
                CommitBuf();
                if (_focusPart == 0) Hour = (_hour + 23) % 24; else Minute = (_minute + 59) % 60;
                e.Handled = true; break;
            case Keys.Back:
                if (_buf.Length > 0) { _buf = _buf[..^1]; Invalidate(); }
                e.Handled = true; break;
            case Keys.D0: case Keys.D1: case Keys.D2: case Keys.D3: case Keys.D4:
            case Keys.D5: case Keys.D6: case Keys.D7: case Keys.D8: case Keys.D9:
            case Keys.NumPad0: case Keys.NumPad1: case Keys.NumPad2: case Keys.NumPad3: case Keys.NumPad4:
            case Keys.NumPad5: case Keys.NumPad6: case Keys.NumPad7: case Keys.NumPad8: case Keys.NumPad9:
                char ch = (char)('0' + (e.KeyCode >= Keys.NumPad0 ? e.KeyCode - Keys.NumPad0 : e.KeyCode - Keys.D0));
                TypeDigit(ch);
                e.Handled = true; break;
        }
    }

    void TypeDigit(char ch)
    {
        if (_buf.Length >= 2) _buf = "";
        _buf += ch;
        if (_focusPart == 0)
        {
            if (int.TryParse(_buf, out int h))
            {
                if (_buf.Length == 2 || h > 2) { Hour = Math.Clamp(h, 0, 23); _buf = ""; _focusPart = 1; }
                else Invalidate();
            }
        }
        else
        {
            if (int.TryParse(_buf, out int m))
            {
                if (_buf.Length == 2 || m > 5) { Minute = Math.Clamp(m, 0, 59); _buf = ""; }
                else Invalidate();
            }
        }
    }

    void CommitBuf()
    {
        if (_buf.Length == 0) return;
        if (int.TryParse(_buf, out int v))
        {
            if (_focusPart == 0) Hour = Math.Clamp(v, 0, 23);
            else Minute = Math.Clamp(v, 0, 59);
        }
        _buf = "";
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Math.Max(8, Height / 4);
        FluentDraw.FillRound(g, r, rad, _th.InputBg);
        Color border = _focused ? _th.Accent : _hover ? Theme.Blend(_th.Accent, _th.Line, 0.5f) : _th.Line;
        FluentDraw.StrokeRound(g, r, rad, border, _focused ? 1.8f : 1f);

        string hh = _focusPart == 0 && _buf.Length > 0 ? _buf : _hour.ToString("00");
        string mm = _focusPart == 1 && _buf.Length > 0 ? _buf : _minute.ToString("00");

        using var font = new Font("Segoe UI Semibold", Math.Max(12f, Height * 0.42f), FontStyle.Regular, GraphicsUnit.Pixel);
        int mid = Width / 2;
        var hr = new Rectangle(4, 0, mid - 10, Height);
        var mr = new Rectangle(mid + 2, 0, mid - 10, Height);
        if (_focused)
        {
            var sel = _focusPart == 0 ? hr : mr;
            using var sb = new SolidBrush(Color.FromArgb(40, _th.Accent));
            g.FillRectangle(sb, Rectangle.Inflate(sel, -2, -6));
        }
        TextRenderer.DrawText(g, hh, font, hr, _th.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, ":", font, new Rectangle(mid - 6, 0, 12, Height), _th.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, mm, font, mr, _th.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

/// <summary>Owner-drawn Dropdown mit Suche, Tooltip und Fluent-Popup.</summary>
sealed class FluentSearchCombo : Control
{
    readonly Theme _th;
    readonly List<(long? Id, string Title)> _all = new();
    readonly ToolTip _tip = new() { InitialDelay = 400, AutoPopDelay = 8000 };
    long? _selectedId;
    string _display = "Kein Projekt";
    bool _hover, _focused, _open;
    DropForm? _drop;

    public long? SelectedId => _selectedId;
    public event EventHandler? SelectedChanged;

    public FluentSearchCombo(Theme th)
    {
        _th = th;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 9.5f);
        Height = 34;
    }

    public void SetItems(IEnumerable<(long? Id, string Title)> items, long? selectedId)
    {
        _all.Clear();
        _all.AddRange(items);
        SelectId(selectedId);
    }

    public void SelectId(long? id)
    {
        var match = _all.FirstOrDefault(x => Nullable.Equals(x.Id, id));
        if (match.Title == null && id != null)
            match = _all.FirstOrDefault(x => x.Id == null);
        if (match.Title == null && _all.Count > 0) match = _all[0];
        _selectedId = match.Title != null ? match.Id : null;
        _display = match.Title ?? "Kein Projekt";
        _tip.SetToolTip(this, _display);
        Invalidate();
        SelectedChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { CloseDrop(); _tip.Dispose(); }
        base.Dispose(disposing);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _focused = true; Invalidate(); }
    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _focused = false;
        // Drop schließt sich selbst bei Deactivate
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnClick(EventArgs e) { base.OnClick(e); ToggleDrop(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Down or Keys.Enter or Keys.Space or Keys.F4) { ToggleDrop(); e.Handled = true; }
        else if (e.KeyCode == Keys.Escape && _open) { CloseDrop(); e.Handled = true; }
    }

    void ToggleDrop()
    {
        if (_open) CloseDrop();
        else OpenDrop();
    }

    void OpenDrop()
    {
        if (_open) return;
        _drop = new DropForm(_th, _all, _selectedId, Font, DeviceDpi);
        _drop.Chosen += (_, item) =>
        {
            _selectedId = item.Id;
            _display = item.Title;
            _tip.SetToolTip(this, _display);
            CloseDrop();
            Invalidate();
            SelectedChanged?.Invoke(this, EventArgs.Empty);
            Focus();
        };
        _drop.Deactivate += (_, _) => BeginInvoke(new Action(CloseDrop));
        var screen = PointToScreen(new Point(0, Height));
        _drop.Width = Math.Max(Width, 280);
        _drop.Location = screen;
        // unterhalb halten
        var wa = Screen.FromControl(this).WorkingArea;
        if (_drop.Bottom > wa.Bottom) _drop.Top = PointToScreen(Point.Empty).Y - _drop.Height;
        if (_drop.Right > wa.Right) _drop.Left = wa.Right - _drop.Width;
        _open = true;
        _drop.Show(FindForm());
        Invalidate();
    }

    void CloseDrop()
    {
        if (_drop == null) return;
        var d = _drop;
        _drop = null;
        _open = false;
        try { d.Close(); d.Dispose(); } catch { }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        int rad = Math.Max(6, Height / 4);
        FluentDraw.FillRound(g, r, rad, _th.InputBg);
        Color border = _focused || _open ? _th.Accent : _hover ? Theme.Blend(_th.Accent, _th.Line, 0.45f) : _th.Line;
        FluentDraw.StrokeRound(g, r, rad, border, _focused || _open ? 1.8f : 1f);

        int arrowW = 22;
        var textR = new Rectangle(10, 0, Width - arrowW - 14, Height);
        TextRenderer.DrawText(g, _display, Font, textR, _th.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        // Chevron
        using var font = new Font(FluentIcons.FontFamily, 9f);
        TextRenderer.DrawText(g, FluentIcons.ChevronDown, font, new Rectangle(Width - arrowW - 2, 0, arrowW, Height), _th.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    sealed class DropForm : Form
    {
        readonly Theme _th;
        readonly List<(long? Id, string Title)> _all;
        readonly ListBox _list;
        readonly TextBox _search;
        readonly ToolTip _tip = new();
        long? _prefer;

        public event EventHandler<(long? Id, string Title)>? Chosen;

        public DropForm(Theme th, List<(long? Id, string Title)> all, long? selectedId, Font font, int dpi)
        {
            _th = th;
            _all = all;
            _prefer = selectedId;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = th.InputBg;
            Font = font;
            AutoScaleMode = AutoScaleMode.None;
            int S(int v) => (int)Math.Round(v * dpi / 96f);

            _search = new TextBox
            {
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = th.Dark ? Color.FromArgb(15, 23, 42) : Color.White,
                ForeColor = th.Text,
                Location = new Point(S(8), S(8)),
                Width = S(260),
                Height = S(26),
            };
            _search.TextChanged += (_, _) => Filter();

            _list = new ListBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = th.InputBg,
                ForeColor = th.Text,
                IntegralHeight = false,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = S(28),
                Location = new Point(S(4), S(40)),
                Width = S(272),
                Height = S(200),
            };
            _list.DrawItem += OnDrawItem;
            _list.Click += (_, _) => PickSelected();
            _list.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter) { PickSelected(); e.Handled = true; }
                else if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
            };
            _list.MouseMove += (_, e) =>
            {
                int i = _list.IndexFromPoint(e.Location);
                if (i >= 0 && _list.Items[i] is Entry en) _tip.SetToolTip(_list, en.Title);
            };
            _search.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Down && _list.Items.Count > 0) { _list.Focus(); _list.SelectedIndex = 0; e.Handled = true; }
                else if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; }
                else if (e.KeyCode == Keys.Enter) { PickSelected(); e.Handled = true; }
            };

            Controls.Add(_search);
            Controls.Add(_list);
            ClientSize = new Size(S(280), S(248));
            Paint += (_, e) =>
            {
                using var pen = new Pen(th.Line);
                e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            };

            Filter();
            Shown += (_, _) => { _search.Focus(); _search.Select(); };
        }

        void Filter()
        {
            string q = _search.Text.Trim();
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var it in _all)
            {
                if (q.Length > 0 && it.Title.IndexOf(q, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                _list.Items.Add(new Entry(it.Id, it.Title));
            }
            _list.EndUpdate();
            if (_list.Items.Count == 0) return;
            int sel = 0;
            for (int i = 0; i < _list.Items.Count; i++)
                if (_list.Items[i] is Entry en && Nullable.Equals(en.Id, _prefer)) { sel = i; break; }
            _list.SelectedIndex = sel;
        }

        void PickSelected()
        {
            if (_list.SelectedItem is Entry en) Chosen?.Invoke(this, (en.Id, en.Title));
        }

        void OnDrawItem(object? sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0 || e.Index >= _list.Items.Count) return;
            var en = (Entry)_list.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            var bg = sel ? _th.Hover : _th.InputBg;
            using (var b = new SolidBrush(bg)) e.Graphics.FillRectangle(b, e.Bounds);
            if (sel) using (var b = new SolidBrush(_th.Accent)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y + 2, 3, e.Bounds.Height - 4);
            var tr = new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, en.Title, Font, tr, _th.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _tip.Dispose();
            base.Dispose(disposing);
        }

        sealed record Entry(long? Id, string Title)
        {
            public override string ToString() => Title;
        }
    }
}
