using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Lupax.Core;

namespace LupaxDesktop;

/// <summary>
/// Fluent-Zeichenhelfer: float-Geometrie, Stift-Inset (halbe Strichstärke),
/// damit Anti-Alias bei 100/125/150 % DPI nicht am Control-Rand abgeschnitten wird.
/// Kein SetWindowRgn.
/// </summary>
static class FluentDraw
{
    public static float DpiScale(Control c) => Math.Max(1f, c.DeviceDpi / 96f);

    /// <summary>Logische Pixel → Gerätepixel (PerMonitorV2).</summary>
    public static float Ui(Control c, float logicalPx) => logicalPx * DpiScale(c);

    public static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        // Radius darf half height sein (Pill) – nicht mit <= d auf Rechteck zurückfallen
        float maxRad = Math.Min(r.Width, r.Height) / 2f;
        if (maxRad < 0.5f || r.Width < 1f || r.Height < 1f)
        {
            p.AddRectangle(r);
            return p;
        }
        float rad = Math.Clamp(radius, 0f, maxRad);
        float d = rad * 2f;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>
    /// Rechteck so insetten, dass ein zentrierter Stroke der Breite <paramref name="penWidth"/>
    /// inkl. AA-Fransen vollständig innerhalb von <paramref name="client"/> bleibt.
    /// </summary>
    public static RectangleF ContentBounds(Rectangle client, float penWidth)
    {
        // Hälfte Stift + 0.5 px AA-Puffer (skaliert mit DPI über penWidth)
        float pad = penWidth * 0.5f + 0.5f;
        float w = client.Width - pad * 2f;
        float h = client.Height - pad * 2f;
        if (w < 1f) w = 1f;
        if (h < 1f) h = 1f;
        return new RectangleF(client.X + pad, client.Y + pad, w, h);
    }

    public static void FillParentBg(Graphics g, Control c)
    {
        Color bg = c.Parent?.BackColor ?? c.BackColor;
        if (bg.A == 0) bg = SystemColors.Control;
        using var b = new SolidBrush(bg);
        g.FillRectangle(b, c.ClientRectangle);
    }

    public static void FillRound(Graphics g, RectangleF r, float radius, Color fill)
    {
        using var b = new SolidBrush(fill);
        using var path = RoundRect(r, radius);
        g.FillPath(b, path);
    }

    public static void StrokeRound(Graphics g, RectangleF r, float radius, Color stroke, float width = 1f)
    {
        using var pen = new Pen(stroke, Math.Max(0.75f, width))
        {
            Alignment = PenAlignment.Center,
            LineJoin = LineJoin.Round,
        };
        using var path = RoundRect(r, radius);
        g.DrawPath(pen, path);
    }

    public static void Prepare(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.CompositingMode = CompositingMode.SourceOver;
        g.CompositingQuality = CompositingQuality.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }
}

/// <summary>Primär- (Akzent) oder Sekundär-Button im Fluent-Look.</summary>
sealed class FluentButton : Control, IButtonControl
{
    readonly Theme _th;
    readonly bool _primary;
    readonly bool _destructive;
    bool _hover, _down;
    DialogResult _dialogResult;

    public DialogResult DialogResult { get => _dialogResult; set => _dialogResult = value; }
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => base.Text ?? "";
        set { base.Text = value ?? ""; Invalidate(); }
    }

    public FluentButton(Theme th, string text, bool primary, bool destructive = false)
    {
        _th = th;
        _primary = primary;
        _destructive = destructive;
        Text = text;
        // Opaque + kein Transparent: Ecken = Parent-Bg, kein schwarzer Double-Buffer
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = th.Bg;
        TabStop = true;
        Cursor = Cursors.Hand;
        Size = new Size(100, 32);
        Font = new Font("Segoe UI Semibold", 9.5f);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { /* OnPaint füllt alles */ }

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
        FluentDraw.Prepare(g);
        FluentDraw.FillParentBg(g, this);

        float penW = FluentDraw.Ui(this, 1f);
        var r = FluentDraw.ContentBounds(ClientRectangle, penW);
        float rad = Math.Max(FluentDraw.Ui(this, 6f), r.Height / 4f);
        Color bg, fg, border;
        if (_destructive)
        {
            Color danger = _th.Stop;
            bg = !Enabled ? _th.Bg
                : _down ? Theme.Blend(danger, _th.Bg, 0.55f)
                : _hover ? Theme.Blend(danger, _th.Bg, 0.88f) : _th.Bg;
            fg = Enabled ? danger : _th.Faint;
            border = Enabled ? danger : _th.Line;
        }
        else if (_primary)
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
        FluentDraw.StrokeRound(g, r, rad, border, penW);
        var textR = Rectangle.Round(r);
        TextRenderer.DrawText(g, Text, Font, textR, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(textR, -3, -3));
    }
}

/// <summary>Kleine Chip-Schaltfläche (z. B. „Jetzt“, „-15 min“).</summary>
sealed class FluentChip : Control
{
    readonly Theme _th;
    bool _hover, _down;

    public FluentChip(Theme th, string text)
    {
        _th = th;
        Text = text;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = th.Bg;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 8.5f);
        Size = new Size(72, 28);
        MinimumSize = new Size(56, 28);
        TabStop = false;
        Margin = new Padding(0, 0, 8, 0);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _down = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _down = false; Invalidate(); }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentDraw.Prepare(g);
        FluentDraw.FillParentBg(g, this);

        float penW = FluentDraw.Ui(this, 1f);
        var r = FluentDraw.ContentBounds(ClientRectangle, penW);
        // Pill bzw. ~7 px Radius (DPI-skaliert), Ecken = Dialog-Hintergrund (FillParentBg)
        float rad = Math.Min(r.Height / 2f, Math.Max(FluentDraw.Ui(this, 7f), r.Height * 0.45f));
        Color bg = _down ? Theme.Blend(_th.Accent, _th.Bg, 0.78f)
            : _hover ? _th.Hover
            : (_th.Dark ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249));
        Color border = _hover || _down ? Theme.Blend(_th.Accent, _th.Line, 0.45f) : _th.Line;
        FluentDraw.FillRound(g, r, rad, bg);
        FluentDraw.StrokeRound(g, r, rad, border, penW);
        // Text in leicht insettem Rechteck, damit es nicht am unteren Rand abgeschnitten wirkt
        var textR = Rectangle.Round(RectangleF.Inflate(r, -FluentDraw.Ui(this, 2f), -FluentDraw.Ui(this, 1f)));
        TextRenderer.DrawText(g, Text, Font, textR, _th.Text,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}

/// <summary>HH : MM Zeitfeld mit Tastatur, Mausrad und Segment-Pill.</summary>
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
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = th.Bg;
        TabStop = true;
        Font = new Font("Segoe UI Semibold", 16f);
        Size = new Size(140, 40);
        Cursor = Cursors.IBeam;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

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
        FluentDraw.Prepare(g);
        FluentDraw.FillParentBg(g, this);

        float penW = _focused ? FluentDraw.Ui(this, 1.6f) : FluentDraw.Ui(this, 1f);
        var r = FluentDraw.ContentBounds(ClientRectangle, penW);
        float rad = Math.Max(FluentDraw.Ui(this, 8f), r.Height / 2f - FluentDraw.Ui(this, 2f));
        FluentDraw.FillRound(g, r, rad, _th.InputBg);
        Color border = _focused ? _th.Accent : _hover ? Theme.Blend(_th.Accent, _th.Line, 0.5f) : _th.Line;
        FluentDraw.StrokeRound(g, r, rad, border, penW);

        string hh = _focusPart == 0 && _buf.Length > 0 ? _buf : _hour.ToString("00");
        string mm = _focusPart == 1 && _buf.Length > 0 ? _buf : _minute.ToString("00");

        float fontPx = Math.Max(FluentDraw.Ui(this, 12f), Height * 0.42f);
        using var font = new Font("Segoe UI Semibold", fontPx, FontStyle.Regular, GraphicsUnit.Pixel);
        float mid = Width / 2f;
        // Text-Segmente leicht innen; Highlight-Pill nochmals inset vom Feld-Rand
        float segPadX = FluentDraw.Ui(this, 8f);
        float gap = FluentDraw.Ui(this, 4f);
        var hr = new Rectangle(
            (int)Math.Round(segPadX),
            0,
            (int)Math.Round(mid - segPadX - gap),
            Height);
        var mr = new Rectangle(
            (int)Math.Round(mid + gap),
            0,
            (int)Math.Round(Width - mid - segPadX - gap),
            Height);
        if (_focused)
        {
            var sel = _focusPart == 0 ? hr : mr;
            // Inset vom inneren Feld-Rand auf allen Seiten (DPI-skaliert), vertikal zentriert
            float inset = FluentDraw.Ui(this, 4f);
            float pillX = Math.Max(r.X + inset, sel.X + FluentDraw.Ui(this, 2f));
            float pillY = r.Y + inset;
            float pillRight = Math.Min(r.Right - inset, sel.Right - FluentDraw.Ui(this, 2f));
            float pillBottom = r.Bottom - inset;
            float pillW = Math.Max(FluentDraw.Ui(this, 8f), pillRight - pillX);
            float pillH = Math.Max(FluentDraw.Ui(this, 8f), pillBottom - pillY);
            var pill = new RectangleF(pillX, pillY, pillW, pillH);
            float pillRad = pill.Height / 2f; // echte Pill
            FluentDraw.FillRound(g, pill, pillRad, Color.FromArgb(55, _th.Accent));
        }
        TextRenderer.DrawText(g, hh, font, hr, _th.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        int colonW = (int)Math.Round(FluentDraw.Ui(this, 12f));
        TextRenderer.DrawText(g, ":", font, new Rectangle((int)Math.Round(mid) - colonW / 2, 0, colonW, Height), _th.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
        TextRenderer.DrawText(g, mm, font, mr, _th.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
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
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = th.Bg;
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI", 9.5f);
        Height = 34;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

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
        _drop.Width = Math.Max(Width, LogicalToDeviceUnits(280));
        _drop.Location = screen;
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
        FluentDraw.Prepare(g);
        FluentDraw.FillParentBg(g, this);

        float penW = (_focused || _open) ? FluentDraw.Ui(this, 1.8f) : FluentDraw.Ui(this, 1f);
        var r = FluentDraw.ContentBounds(ClientRectangle, penW);
        float rad = Math.Max(FluentDraw.Ui(this, 6f), r.Height / 4f);
        FluentDraw.FillRound(g, r, rad, _th.InputBg);
        Color border = _focused || _open ? _th.Accent : _hover ? Theme.Blend(_th.Accent, _th.Line, 0.45f) : _th.Line;
        FluentDraw.StrokeRound(g, r, rad, border, penW);

        int arrowW = LogicalToDeviceUnits(22);
        int padL = LogicalToDeviceUnits(10);
        var textR = new Rectangle(padL, 0, Width - arrowW - padL - LogicalToDeviceUnits(4), Height);
        TextRenderer.DrawText(g, _display, Font, textR, _th.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        using var font = new Font(FluentIcons.FontFamily, Math.Max(8f, 9f * FluentDraw.DpiScale(this)));
        TextRenderer.DrawText(g, FluentIcons.ChevronDown, font, new Rectangle(Width - arrowW - LogicalToDeviceUnits(2), 0, arrowW, Height), _th.Muted,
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

/// <summary>Datums-Pill (dd.MM.yyyy + Kalender-Glyph), öffnet themed MonthCalendar-Popup.</summary>
sealed class FluentDateEdit : Control
{
    readonly Theme _th;
    DateTime _value;
    DateTime? _maxDate, _minDate;
    bool _hover, _focused, _open;
    CalendarPopup? _popup;

    public DateTime Value
    {
        get => _value.Date;
        set
        {
            var d = value.Date;
            if (_maxDate != null && d > _maxDate.Value.Date) d = _maxDate.Value.Date;
            if (_minDate != null && d < _minDate.Value.Date) d = _minDate.Value.Date;
            if (d == _value.Date) return;
            _value = d;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public DateTime? MaxDate
    {
        get => _maxDate;
        set { _maxDate = value; if (value != null && _value.Date > value.Value.Date) Value = value.Value; }
    }

    public DateTime? MinDate
    {
        get => _minDate;
        set { _minDate = value; if (value != null && _value.Date < value.Value.Date) Value = value.Value; }
    }

    public event EventHandler? ValueChanged;

    public FluentDateEdit(Theme th, DateTime value)
    {
        _th = th;
        _value = value.Date;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = th.Bg;
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = new Font("Segoe UI Semibold", 11f);
        Size = new Size(148, 40);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void Dispose(bool disposing)
    {
        if (disposing) ClosePopup();
        base.Dispose(disposing);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); _focused = true; Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); _focused = false; Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnClick(EventArgs e) { base.OnClick(e); TogglePopup(); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Enter or Keys.Space or Keys.F4) { TogglePopup(); e.Handled = true; }
        else if (e.KeyCode == Keys.Escape && _open) { ClosePopup(); e.Handled = true; }
        else if (e.KeyCode == Keys.Left) { Value = Value.AddDays(-1); e.Handled = true; }
        else if (e.KeyCode == Keys.Right) { Value = Value.AddDays(1); e.Handled = true; }
        else if (e.KeyCode == Keys.Up) { Value = Value.AddDays(-7); e.Handled = true; }
        else if (e.KeyCode == Keys.Down) { Value = Value.AddDays(7); e.Handled = true; }
        else if (e.KeyCode == Keys.PageUp) { Value = Value.AddMonths(-1); e.Handled = true; }
        else if (e.KeyCode == Keys.PageDown) { Value = Value.AddMonths(1); e.Handled = true; }
    }

    void TogglePopup()
    {
        if (_open) ClosePopup();
        else OpenPopup();
    }

    void OpenPopup()
    {
        if (_open) return;
        ClosePopup();
        _popup = new CalendarPopup(_th, _value, _minDate, _maxDate, Font);
        _popup.Chosen += (_, d) => { Value = d; ClosePopup(); Focus(); };
        _popup.Deactivate += (_, _) => ClosePopup();
        var screen = PointToScreen(new Point(0, Height + 2));
        _popup.StartPosition = FormStartPosition.Manual;
        _popup.Location = screen;
        _open = true;
        _popup.Show(FindForm());
        Invalidate();
    }

    void ClosePopup()
    {
        if (_popup == null) { _open = false; return; }
        var p = _popup;
        _popup = null;
        _open = false;
        try { p.Close(); p.Dispose(); } catch { }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentDraw.Prepare(g);
        FluentDraw.FillParentBg(g, this);

        float penW = (_focused || _open) ? FluentDraw.Ui(this, 1.6f) : FluentDraw.Ui(this, 1f);
        var r = FluentDraw.ContentBounds(ClientRectangle, penW);
        float rad = Math.Max(FluentDraw.Ui(this, 8f), r.Height / 2f - FluentDraw.Ui(this, 2f));
        FluentDraw.FillRound(g, r, rad, _th.InputBg);
        Color border = (_focused || _open) ? _th.Accent : _hover ? Theme.Blend(_th.Accent, _th.Line, 0.5f) : _th.Line;
        FluentDraw.StrokeRound(g, r, rad, border, penW);

        int iconW = LogicalToDeviceUnits(28);
        int padL = LogicalToDeviceUnits(12);
        string text = _value.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
        float fontPx = Math.Max(FluentDraw.Ui(this, 11f), Height * 0.32f);
        using var font = new Font("Segoe UI Semibold", fontPx, FontStyle.Regular, GraphicsUnit.Pixel);
        var textR = new Rectangle(padL, 0, Math.Max(8, Width - iconW - padL - LogicalToDeviceUnits(4)), Height);
        TextRenderer.DrawText(g, text, font, textR, _th.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

        using var iconFont = new Font(FluentIcons.FontFamily, Math.Max(9f, 11f * FluentDraw.DpiScale(this)));
        TextRenderer.DrawText(g, FluentIcons.Calendar, iconFont,
            new Rectangle(Width - iconW - LogicalToDeviceUnits(2), 0, iconW, Height),
            _focused || _open ? _th.Accent : _th.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    sealed class CalendarPopup : Form
    {
        readonly MonthCalendar _cal;

        public event EventHandler<DateTime>? Chosen;

        public CalendarPopup(Theme th, DateTime value, DateTime? min, DateTime? max, Font font)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = th.InputBg;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(6);
            KeyPreview = true;

            _cal = new MonthCalendar
            {
                MaxSelectionCount = 1,
                ShowTodayCircle = true,
                BackColor = th.InputBg,
                ForeColor = th.Text,
                TitleBackColor = th.Dark ? Color.FromArgb(30, 41, 59) : th.Accent,
                TitleForeColor = th.Dark ? th.Text : th.AccentText,
                TrailingForeColor = th.Faint,
                Font = font,
                Margin = new Padding(0),
            };
            if (min != null) _cal.MinDate = min.Value.Date;
            if (max != null) _cal.MaxDate = max.Value.Date;
            _cal.SetDate(value.Date);
            _cal.DateSelected += (_, e) => Chosen?.Invoke(this, e.Start.Date);
            Controls.Add(_cal);

            // Rahmen
            Paint += (_, e) =>
            {
                using var pen = new Pen(th.Line, 1f);
                e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            };
            KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { Close(); e.Handled = true; } };
            if (IsHandleCreated) Native.SetDarkTitleBar(Handle, th.Dark);
            else HandleCreated += (_, _) => Native.SetDarkTitleBar(Handle, th.Dark);
        }
    }
}

/// <summary>Mehrzeiliges Textfeld mit Fluent-Rahmen (Radius wie Combo/Date, Akzent-Fokus).</summary>
sealed class FluentMultilineEdit : Control
{
    readonly Theme _th;
    readonly TextBox _inner;
    bool _focused;

    [System.Diagnostics.CodeAnalysis.AllowNull]
    public override string Text
    {
        get => _inner.Text;
        set { _inner.Text = value ?? ""; }
    }

    public FluentMultilineEdit(Theme th)
    {
        _th = th;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = th.Bg;
        TabStop = false;

        _inner = new TextBox
        {
            Multiline = true,
            BorderStyle = BorderStyle.None,
            BackColor = th.InputBg,
            ForeColor = th.Text,
            Font = new Font("Segoe UI", 9.5f),
            ScrollBars = ScrollBars.Vertical,
            AcceptsReturn = true,
        };
        _inner.GotFocus += (_, _) => { _focused = true; Invalidate(); };
        _inner.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        Controls.Add(_inner);
        Height = 56;
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        LayoutInner();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        LayoutInner();
    }

    void LayoutInner()
    {
        int pad = LogicalToDeviceUnits(10);
        int top = LogicalToDeviceUnits(8);
        _inner.SetBounds(pad, top, Math.Max(8, Width - pad * 2), Math.Max(8, Height - top * 2));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentDraw.Prepare(g);
        FluentDraw.FillParentBg(g, this);

        float penW = _focused ? FluentDraw.Ui(this, 1.6f) : FluentDraw.Ui(this, 1f);
        var r = FluentDraw.ContentBounds(ClientRectangle, penW);
        // Gleicher Radius wie FluentSearchCombo / Date (~6–8 logical)
        float rad = Math.Max(FluentDraw.Ui(this, 6f), Math.Min(r.Height / 4f, FluentDraw.Ui(this, 10f)));
        FluentDraw.FillRound(g, r, rad, _th.InputBg);
        Color border = _focused ? _th.Accent : _th.Line;
        FluentDraw.StrokeRound(g, r, rad, border, penW);
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _inner.Focus();
    }
}
