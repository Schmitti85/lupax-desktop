using Lupax.Core;

namespace LupaxDesktop;

/// <summary>Fake-Daten für Preview (kein API-Zugriff).</summary>
static class DayDetailPreviewData
{
    public static WorkScheduleDetail SampleDetail(bool withEnd = true)
    {
        var day = DateTime.Today.AddDays(-1);
        var start = new DateTimeOffset(day.Year, day.Month, day.Day, 8, 5, 0, TimeZoneInfo.Local.GetUtcOffset(day));
        var pause1Start = start.AddHours(3).AddMinutes(25);
        var pause1End = pause1Start.AddMinutes(18);
        var pause2Start = start.AddHours(5).AddMinutes(40);
        var pause2End = pause2Start.AddMinutes(32);
        var end = withEnd ? start.AddHours(8).AddMinutes(47) : (DateTimeOffset?)null;
        return new WorkScheduleDetail
        {
            Id = "preview-ws-1",
            OrganizationId = "preview-org",
            DateIn = start,
            DateOut = end,
            Comment = "Aufbau Messe – Preview",
            ProjectId = 1,
            ProjectTitle = "26-1181 - DFB AO Bundestag Messe FFM",
            Breaks =
            {
                new BreakEntry { Id = "brk-1", Start = pause1Start, End = pause1End },
                new BreakEntry { Id = "brk-2", Start = pause2Start, End = pause2End },
            },
        };
    }

    public static IReadOnlyList<WorkScheduleDetail> SampleDay(int count = 2)
    {
        var a = SampleDetail(true);
        if (count < 2) return new[] { a };
        var bStart = a.DateIn.AddHours(10);
        var b = new WorkScheduleDetail
        {
            Id = "preview-ws-2",
            OrganizationId = a.OrganizationId,
            DateIn = bStart,
            DateOut = bStart.AddHours(2).AddMinutes(15),
            Comment = "Zweiter Eintrag",
            ProjectTitle = "Kurzprojekt",
            ProjectId = 2,
            Breaks = { },
        };
        return new[] { a, b };
    }

    public static IReadOnlyList<ProjectOption> SampleProjects() => new List<ProjectOption>
    {
        new() { Id = 1, Title = "26-1181 - DFB AO Bundestag Messe FFM" },
        new() { Id = 2, Title = "Kurzprojekt" },
        new() { Id = 3, Title = "Weiteres Projekt mit längerem Namen zum Testen" },
    };
}

/// <summary>Vertikale Timeline: Kommen → Pausen (Edit/✕) → Gehen, Projekt-Chip, Summen.</summary>
sealed class DayTimelinePanel : Control
{
    readonly Theme _th;
    WorkScheduleDetail? _entry;
    readonly List<Hit> _hits = new();
    int _hoverHit = -1;

    public event EventHandler<BreakEntry>? EditPause;
    public event EventHandler<BreakEntry>? RemovePause;

    public DayTimelinePanel(Theme th)
    {
        _th = th;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
        BackColor = th.Bg;
        Font = new Font("Segoe UI", 9.5f);
        MinimumSize = new Size(200, 80);
    }

    public void Bind(WorkScheduleDetail entry)
    {
        _entry = entry;
        RecalcHeight();
        Invalidate();
    }

    float Dpi => DeviceDpi / 96f;
    int S(int v) => (int)Math.Round(v * Dpi);

    void RecalcHeight()
    {
        if (_entry == null) { Height = S(80); return; }
        int pauses = _entry.Breaks.Count;
        int rows = 2 + pauses; // kommen + gehen + pauses
        int h = S(8) + rows * S(36) + S(28) /* project chip */ + S(52) /* stats */ + S(8);
        if (string.IsNullOrEmpty(_entry.ProjectTitle)) h -= S(28);
        Height = Math.Max(S(100), h);
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        FluentDraw.Prepare(g);
        FluentDraw.FillParentBg(g, this);
        _hits.Clear();
        if (_entry == null) return;

        var e0 = _entry;
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        int left = S(18);
        int lineX = S(10);
        int y = S(6);
        int rowH = S(34);
        int contentRight = Width - S(8);
        int textLeft = left + S(4);

        // Vertikale Linie: ~2 px @100 % DPI, höherer Kontrast, durchgehend zwischen den Dots
        int nodeCount = 2 + e0.Breaks.Count; // Kommen + Pausen + Gehen
        int firstY = y + rowH / 2;
        int lastY = y + (nodeCount - 1) * rowH + rowH / 2;
        float lineW = FluentDraw.Ui(this, 2f);
        Color lineColor = _th.Dark
            ? Color.FromArgb(148, 163, 184)   // slate-400
            : Color.FromArgb(100, 116, 139); // slate-500
        using (var pen = new Pen(lineColor, lineW) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            g.DrawLine(pen, lineX, firstY, lineX, lastY);

        // Kommen
        DrawNode(g, lineX, y + rowH / 2, _th.Go);
        DrawBadge(g, textLeft, y, "Kommen", _th.Go, out int badgeW);
        string kommenTime = Format.Hm(e0.DateIn);
        string kommenDate = e0.DateIn.ToLocalTime().ToString("ddd dd.MM.yyyy", de);
        TextRenderer.DrawText(g, kommenTime + "  ·  " + kommenDate, Font,
            new Rectangle(textLeft + badgeW + S(8), y, contentRight - textLeft - badgeW - S(8), rowH),
            _th.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        y += rowH;

        // Pausen
        using var pauseFont = new Font(FluentIcons.FontFamily, Math.Max(9f, 10f * Dpi));
        using var actionFont = new Font(FluentIcons.FontFamily, Math.Max(8f, 9.5f * Dpi));
        foreach (var b in e0.Breaks)
        {
            DrawNode(g, lineX, y + rowH / 2, _th.Break);
            int iconBox = S(22);
            TextRenderer.DrawText(g, FluentIcons.Pause, pauseFont,
                new Rectangle(textLeft, y, iconBox, rowH), _th.Break,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            string dur = b.End != null ? Format.HmShort(b.DurationMs) + " h" : "läuft";
            string range = Format.Hm(b.Start) + (b.End != null ? "–" + Format.Hm(b.End.Value) : "–…");
            string line = range + "  ·  " + dur;

            int btnSize = S(26);
            int btnGap = S(4);
            int removeX = contentRight - btnSize;
            int editX = removeX - btnGap - btnSize;
            var textR = new Rectangle(textLeft + iconBox + S(4), y, Math.Max(8, editX - textLeft - iconBox - S(8)), rowH);
            TextRenderer.DrawText(g, line, Font, textR, _th.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

            var editR = new Rectangle(editX, y + (rowH - btnSize) / 2, btnSize, btnSize);
            var remR = new Rectangle(removeX, y + (rowH - btnSize) / 2, btnSize, btnSize);
            int editIdx = _hits.Count;
            _hits.Add(new Hit(editR, HitKind.Edit, b));
            int remIdx = _hits.Count;
            _hits.Add(new Hit(remR, HitKind.Remove, b));
            DrawIconBtn(g, editR, FluentIcons.Edit, actionFont, editIdx == _hoverHit);
            DrawIconBtn(g, remR, FluentIcons.ChromeClose, actionFont, remIdx == _hoverHit, danger: true);
            y += rowH;
        }

        // Gehen
        DrawNode(g, lineX, y + rowH / 2, _th.Stop);
        DrawBadge(g, textLeft, y, "Gehen", _th.Stop, out int gehenW);
        string gehenText = e0.DateOut != null
            ? Format.Hm(e0.DateOut.Value) + "  ·  " + e0.DateOut.Value.ToLocalTime().ToString("ddd dd.MM.yyyy", de)
            : "noch offen";
        TextRenderer.DrawText(g, gehenText, Font,
            new Rectangle(textLeft + gehenW + S(8), y, contentRight - textLeft - gehenW - S(8), rowH),
            e0.DateOut != null ? _th.Text : _th.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        y += rowH + S(6);

        // Projekt-Chip
        if (!string.IsNullOrEmpty(e0.ProjectTitle))
        {
            int chipH = S(24);
            string title = e0.ProjectTitle!;
            using var chipFont = new Font("Segoe UI", Math.Max(8f, 8.5f * Dpi));
            var size = TextRenderer.MeasureText(title, chipFont, new Size(contentRight - textLeft, chipH),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            int chipW = Math.Min(contentRight - textLeft, size.Width + S(16));
            var chip = new RectangleF(textLeft, y, chipW, chipH);
            float rad = chipH / 2f;
            Color chipBg = _th.Dark ? Color.FromArgb(30, 41, 59) : Color.FromArgb(241, 245, 249);
            FluentDraw.FillRound(g, chip, rad, chipBg);
            FluentDraw.StrokeRound(g, chip, rad, _th.Line, Math.Max(1f, Dpi * 0.8f));
            TextRenderer.DrawText(g, title, chipFont, Rectangle.Round(chip), _th.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            y += chipH + S(10);
        }
        else y += S(4);

        // Stats: Zeit / Pause / Gesamt
        var now = DateTimeOffset.Now;
        DrawStats(g, textLeft, y, contentRight - textLeft,
            Format.HmShort(e0.GrossMs(now)),
            Format.HmShort(e0.BreakMs),
            Format.HmShort(e0.NetMs(now)));
    }

    void DrawNode(Graphics g, int cx, int cy, Color color)
    {
        // Dot sitzt auf der Linie (kein großer Bg-Halo, der die Linie unterbricht)
        float r = Math.Max(4f, 5f * Dpi);
        using var b = new SolidBrush(color);
        g.FillEllipse(b, cx - r, cy - r, r * 2, r * 2);
        using var pen = new Pen(_th.Bg, Math.Max(1.25f, 1.5f * Dpi));
        g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
    }

    void DrawBadge(Graphics g, int x, int y, string text, Color accent, out int width)
    {
        int h = S(22);
        using var font = new Font("Segoe UI Semibold", Math.Max(8f, 8.5f * Dpi));
        var size = TextRenderer.MeasureText(text, font, new Size(200, h), TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        width = size.Width + S(12);
        var rect = new RectangleF(x, y + (S(34) - h) / 2f, width, h);
        float rad = h / 2f;
        Color bg = Theme.Blend(accent, _th.Bg, _th.Dark ? 0.75f : 0.88f);
        FluentDraw.FillRound(g, rect, rad, bg);
        TextRenderer.DrawText(g, text, font, Rectangle.Round(rect), accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    void DrawIconBtn(Graphics g, Rectangle r, string glyph, Font font, bool hover, bool danger = false)
    {
        float rad = Math.Max(4f, r.Height * 0.35f);
        Color bg = hover
            ? (danger ? Theme.Blend(_th.Stop, _th.Bg, 0.82f) : _th.Hover)
            : Color.Transparent;
        if (hover)
            FluentDraw.FillRound(g, r, rad, bg);
        Color fg = danger ? (hover ? _th.Stop : _th.Muted) : (hover ? _th.Text : _th.Muted);
        TextRenderer.DrawText(g, glyph, font, r, fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    void DrawStats(Graphics g, int x, int y, int w, string zeit, string pause, string gesamt)
    {
        int blockW = w / 3;
        int h = S(44);
        using var labelFont = new Font("Segoe UI", Math.Max(7.5f, 8f * Dpi));
        using var valueFont = new Font("Segoe UI Semibold", Math.Max(10f, 12f * Dpi));
        using var emphFont = new Font("Segoe UI Semibold", Math.Max(11f, 13.5f * Dpi));

        void Block(int i, string label, string value, bool emph)
        {
            int bx = x + i * blockW;
            var labelR = new Rectangle(bx, y, blockW - S(4), S(16));
            var valueR = new Rectangle(bx, y + S(16), blockW - S(4), S(24));
            TextRenderer.DrawText(g, label, labelFont, labelR, _th.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            TextRenderer.DrawText(g, value + " h", emph ? emphFont : valueFont, valueR, emph ? _th.Text : _th.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (i < 2)
            {
                using var pen = new Pen(_th.Line, 1f);
                g.DrawLine(pen, bx + blockW - S(6), y + S(6), bx + blockW - S(6), y + h - S(6));
            }
        }

        Block(0, "Zeit", zeit, false);
        Block(1, "Pause", pause, false);
        Block(2, "Gesamt", gesamt, true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = HitTest(e.Location);
        if (hit != _hoverHit)
        {
            _hoverHit = hit;
            Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverHit >= 0) { _hoverHit = -1; Cursor = Cursors.Default; Invalidate(); }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        int i = HitTest(e.Location);
        if (i < 0 || i >= _hits.Count) return;
        var h = _hits[i];
        if (h.Kind == HitKind.Edit) EditPause?.Invoke(this, h.Break);
        else if (h.Kind == HitKind.Remove) RemovePause?.Invoke(this, h.Break);
    }

    int HitTest(Point p)
    {
        for (int i = 0; i < _hits.Count; i++)
            if (_hits[i].Bounds.Contains(p)) return i;
        return -1;
    }

    enum HitKind { Edit, Remove }
    readonly record struct Hit(Rectangle Bounds, HitKind Kind, BreakEntry Break);
}

/// <summary>Tagesdetail: Timeline (Kommen / Pausen / Gehen), Summen, Kommentar, Projekt; Speichern / Löschen.</summary>
public sealed class DayDetailDialog : Form
{
    readonly Theme _th;
    readonly List<WorkScheduleDetail> _entries;
    int _index;
    readonly Label _title, _meta, _entrySub, _error;
    readonly DayTimelinePanel _timeline;
    readonly FluentMultilineEdit _comment;
    readonly FluentTimeEdit _endTime;
    readonly FluentDateEdit _endDate;
    readonly FluentButton _save, _delete, _close, _addPause;
    readonly FluentSearchCombo? _entryPick;
    readonly Func<WorkScheduleDetail, DateTimeOffset, string, Task<string?>>? _onSave;
    readonly Func<WorkScheduleDetail, Task<string?>>? _onDelete;
    readonly Func<WorkScheduleDetail, BreakEntry?, Task<BreakEntry?>>? _onEditPause;
    readonly Func<WorkScheduleDetail, BreakEntry, Task<string?>>? _onRemovePause;

    public DayDetailDialog(
        Theme theme,
        IReadOnlyList<WorkScheduleDetail> entries,
        string dayLabel,
        Func<WorkScheduleDetail, DateTimeOffset, string, Task<string?>>? onSave = null,
        Func<WorkScheduleDetail, Task<string?>>? onDelete = null,
        Func<WorkScheduleDetail, BreakEntry?, Task<BreakEntry?>>? onEditPause = null,
        Func<WorkScheduleDetail, BreakEntry, Task<string?>>? onRemovePause = null)
    {
        if (entries.Count == 0) throw new ArgumentException("entries");
        _th = theme;
        _entries = entries.ToList();
        _onSave = onSave;
        _onDelete = onDelete;
        _onEditPause = onEditPause;
        _onRemovePause = onRemovePause;

        Text = "Lupax Desktop – Arbeitsübersicht";
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);
        BackColor = theme.Bg;
        ForeColor = theme.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        int contentW = S(420);

        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, BackColor = theme.Bg };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, contentW));

        _title = new Label
        {
            Text = "Arbeitsübersicht", AutoSize = true,
            Font = new Font("Segoe UI Semibold", 12.5f),
            ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4),
        };
        _meta = new Label
        {
            Text = dayLabel, AutoSize = true, MaximumSize = new Size(contentW, 0),
            ForeColor = theme.Muted, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8), Tag = "muted",
        };
        t.Controls.Add(_title);
        t.Controls.Add(_meta);

        _entrySub = new Label
        {
            AutoSize = true, MaximumSize = new Size(contentW, 0), Visible = false,
            ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8),
            Font = new Font("Segoe UI Semibold", 9.5f),
        };
        t.Controls.Add(_entrySub);

        if (_entries.Count > 1)
        {
            _entryPick = new FluentSearchCombo(theme) { Width = contentW, Height = S(34), Margin = new Padding(0, 0, 0, 10) };
            var items = new List<(long? Id, string Title)>();
            for (int i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                items.Add((i, (i + 1) + ". " + Format.Hm(e.DateIn) + (e.DateOut != null ? "–" + Format.Hm(e.DateOut.Value) : "–…")
                    + (string.IsNullOrEmpty(e.ProjectTitle) ? "" : " · " + e.ProjectTitle)));
            }
            _entryPick.SetItems(items, 0);
            _entryPick.SelectedChanged += (_, _) =>
            {
                int idx = (int)(_entryPick.SelectedId ?? 0);
                _index = Math.Clamp(idx, 0, _entries.Count - 1);
                BindEntry();
            };
            t.Controls.Add(_entryPick);
        }

        _timeline = new DayTimelinePanel(theme) { Width = contentW, Margin = new Padding(0, 0, 0, 8) };
        _timeline.EditPause += async (_, b) => await EditPauseAsync(b);
        _timeline.RemovePause += async (_, b) => await RemovePauseAsync(b);
        t.Controls.Add(_timeline);

        _addPause = new FluentButton(theme, "+ Pause", primary: false) { Size = new Size(S(100), S(30)), Margin = new Padding(0, 0, 0, 12) };
        _addPause.Click += async (_, _) => await EditPauseAsync(null);
        t.Controls.Add(_addPause);

        var endLabel = new Label { Text = "Ende", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) };
        t.Controls.Add(endLabel);
        var endRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8) };
        _endTime = new FluentTimeEdit(theme, 17, 0) { Size = new Size(S(132), S(40)), Margin = new Padding(0, 0, S(10), S(4)) };
        _endDate = new FluentDateEdit(theme, DateTime.Today) { Size = new Size(S(148), S(40)), Margin = new Padding(0, 0, 0, S(4)) };
        endRow.Controls.Add(_endTime);
        endRow.Controls.Add(new Label { Text = "Uhr", AutoSize = true, ForeColor = theme.Muted, BackColor = theme.Bg, Margin = new Padding(0, S(12), S(10), 0) });
        endRow.Controls.Add(_endDate);
        t.Controls.Add(endRow);

        var cLabel = new Label { Text = "Kommentar", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) };
        _comment = new FluentMultilineEdit(theme)
        {
            Width = contentW, Height = S(56),
            Margin = new Padding(0, 0, 0, 8),
        };
        t.Controls.Add(cLabel);
        t.Controls.Add(_comment);

        _error = new Label
        {
            AutoSize = true, MaximumSize = new Size(contentW, 0), Visible = false,
            ForeColor = theme.ErrorText, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8), Tag = "error",
        };
        t.Controls.Add(_error);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = true,
            BackColor = theme.Bg, Margin = new Padding(0, 8, 0, 0),
        };
        int btnH = S(34);
        _close = new FluentButton(theme, "Schließen", primary: false) { Size = new Size(S(100), btnH), DialogResult = DialogResult.Cancel, Margin = new Padding(S(8), 0, 0, S(4)) };
        _save = new FluentButton(theme, "Speichern", primary: true) { Size = new Size(S(108), btnH), Margin = new Padding(S(8), 0, 0, S(4)) };
        _delete = new FluentButton(theme, "Löschen", primary: false, destructive: true) { Size = new Size(S(100), btnH), Margin = new Padding(0, 0, 0, S(4)) };
        _save.Click += async (_, _) => await SaveAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        buttons.Controls.Add(_close);
        buttons.Controls.Add(_save);
        buttons.Controls.Add(_delete);
        t.Controls.Add(buttons);
        Controls.Add(t);

        CancelButton = _close;
        if (IsHandleCreated) Native.SetDarkTitleBar(Handle, theme.Dark);
        else HandleCreated += (_, _) => Native.SetDarkTitleBar(Handle, theme.Dark);
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); e.Handled = true; } };

        BindEntry();
        Shown += (_, _) => { Activate(); _endTime.Focus(); };
    }

    WorkScheduleDetail Current => _entries[_index];

    void BindEntry()
    {
        var e = Current;
        bool multi = _entries.Count > 1;
        if (_entryPick != null) _entryPick.Visible = multi;
        if (!multi)
        {
            string sub = Format.Hm(e.DateIn) + (e.DateOut != null ? "–" + Format.Hm(e.DateOut.Value) : "–…");
            if (!string.IsNullOrEmpty(e.ProjectTitle)) sub += " · " + e.ProjectTitle;
            _entrySub.Text = sub;
            _entrySub.Visible = true;
        }
        else _entrySub.Visible = false;

        _timeline.Bind(e);
        _comment.Text = e.Comment ?? "";
        var end = e.DateOut ?? e.DateIn.AddHours(8);
        _endTime.SetTime(end.LocalDateTime.Hour, end.LocalDateTime.Minute);
        _endDate.Value = end.LocalDateTime.Date;
        _error.Visible = false;
        // Dialog mitwachsen lassen
        PerformLayout();
    }

    DateTimeOffset ReadEnd()
    {
        var d = _endDate.Value.Date;
        var local = d.AddHours(_endTime.Hour).AddMinutes(_endTime.Minute);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    async Task SaveAsync()
    {
        if (_onSave == null) { DialogResult = DialogResult.OK; Close(); return; }
        _save.Enabled = false;
        try
        {
            var err = await _onSave(Current, ReadEnd(), _comment.Text.Trim());
            if (err != null) { _error.Text = err; _error.Visible = true; return; }
            Current.DateOut = ReadEnd();
            Current.Comment = _comment.Text.Trim();
            DialogResult = DialogResult.OK;
            Close();
        }
        finally { _save.Enabled = true; }
    }

    async Task DeleteAsync()
    {
        using var confirm = new DeleteConfirmDialog(_th, "Eintrag löschen?", "Diesen Arbeitseintrag wirklich löschen? Das kann nicht rückgängig gemacht werden.");
        if (confirm.ShowDialog(this) != DialogResult.Yes) return;
        if (_onDelete == null) { DialogResult = DialogResult.Abort; Close(); return; }
        _delete.Enabled = false;
        try
        {
            var err = await _onDelete(Current);
            if (err != null) { _error.Text = err; _error.Visible = true; return; }
            DialogResult = DialogResult.Abort;
            Close();
        }
        finally { _delete.Enabled = true; }
    }

    async Task EditPauseAsync(BreakEntry? existing)
    {
        BreakEntry? result;
        if (_onEditPause != null)
            result = await _onEditPause(Current, existing);
        else
        {
            using var dlg = new PauseEditDialog(_th, existing, Current.DateIn, Current.DateOut ?? Current.DateIn.AddHours(10));
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            result = dlg.Result;
        }
        if (result == null) return;
        if (existing == null) Current.Breaks.Add(result);
        else
        {
            existing.Start = result.Start;
            existing.End = result.End;
            existing.Id = result.Id ?? existing.Id;
        }
        Current.Breaks = Current.Breaks.OrderBy(b => b.Start).ToList();
        BindEntry();
    }

    async Task RemovePauseAsync(BreakEntry brk)
    {
        using var confirm = new DeleteConfirmDialog(_th, "Pause entfernen?", "Diese Pause wirklich entfernen?");
        if (confirm.ShowDialog(this) != DialogResult.Yes) return;
        if (_onRemovePause != null)
        {
            var err = await _onRemovePause(Current, brk);
            if (err != null) { _error.Text = err; _error.Visible = true; return; }
        }
        Current.Breaks.Remove(brk);
        BindEntry();
    }
}

/// <summary>Pause bearbeiten / anlegen (Start–Ende, Dauer).</summary>
public sealed class PauseEditDialog : Form
{
    readonly FluentTimeEdit _start, _end;
    readonly Label _dur, _error;
    public BreakEntry? Result { get; private set; }

    public PauseEditDialog(Theme theme, BreakEntry? existing, DateTimeOffset minStart, DateTimeOffset maxEnd)
    {
        Text = "Lupax Desktop – Pause bearbeiten";
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);
        BackColor = theme.Bg;
        ForeColor = theme.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        int contentW = S(320);

        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill, BackColor = theme.Bg };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, contentW));
        t.Controls.Add(new Label
        {
            Text = existing == null ? "Pause hinzufügen" : "Pause bearbeiten",
            AutoSize = true, Font = new Font("Segoe UI Semibold", 12.5f),
            ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 12),
        });

        var s0 = existing?.Start ?? minStart.AddHours(4);
        var e0 = existing?.End ?? s0.AddMinutes(30);
        t.Controls.Add(new Label { Text = "Beginn", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) });
        _start = new FluentTimeEdit(theme, s0.LocalDateTime.Hour, s0.LocalDateTime.Minute) { Size = new Size(S(132), S(40)), Margin = new Padding(0, 0, 0, 8) };
        t.Controls.Add(_start);
        t.Controls.Add(new Label { Text = "Ende", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) });
        _end = new FluentTimeEdit(theme, e0.LocalDateTime.Hour, e0.LocalDateTime.Minute) { Size = new Size(S(132), S(40)), Margin = new Padding(0, 0, 0, 8) };
        t.Controls.Add(_end);
        _dur = new Label { AutoSize = true, ForeColor = theme.Muted, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8), Tag = "muted" };
        t.Controls.Add(_dur);
        _error = new Label { AutoSize = true, Visible = false, ForeColor = theme.ErrorText, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8), Tag = "error" };
        t.Controls.Add(_error);

        void UpdateDur(object? s, EventArgs e)
        {
            var a = Combine(minStart, _start.Hour, _start.Minute);
            var b = Combine(minStart, _end.Hour, _end.Minute);
            if (b <= a) b = b.AddDays(1);
            _dur.Text = "Dauer: " + Format.HmShort((b - a).TotalMilliseconds) + " h";
        }
        _start.ValueChanged += UpdateDur;
        _end.ValueChanged += UpdateDur;
        UpdateDur(null, EventArgs.Empty);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, BackColor = theme.Bg, Margin = new Padding(0, 8, 0, 0) };
        var cancel = new FluentButton(theme, "Abbrechen", primary: false) { Size = new Size(S(100), S(34)), DialogResult = DialogResult.Cancel, Margin = new Padding(S(8), 0, 0, 0) };
        var ok = new FluentButton(theme, "Bestätigen", primary: true) { Size = new Size(S(108), S(34)), Margin = new Padding(0) };
        ok.Click += (_, _) =>
        {
            var a = Combine(minStart, _start.Hour, _start.Minute);
            var b = Combine(minStart, _end.Hour, _end.Minute);
            if (b <= a) b = b.AddDays(1);
            if (a < minStart || (maxEnd != default && b > maxEnd.AddHours(1)))
            {
                _error.Text = "Pause muss innerhalb der Arbeitszeit liegen.";
                _error.Visible = true;
                return;
            }
            Result = new BreakEntry { Id = existing?.Id, Start = a, End = b };
            DialogResult = DialogResult.OK;
            Close();
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        t.Controls.Add(buttons);
        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = cancel;
        if (IsHandleCreated) Native.SetDarkTitleBar(Handle, theme.Dark);
        else HandleCreated += (_, _) => Native.SetDarkTitleBar(Handle, theme.Dark);
        Shown += (_, _) => { Activate(); _start.Focus(); };
    }

    static DateTimeOffset Combine(DateTimeOffset dayRef, int hour, int minute)
    {
        var d = dayRef.LocalDateTime.Date.AddHours(hour).AddMinutes(minute);
        return new DateTimeOffset(d, TimeZoneInfo.Local.GetUtcOffset(d));
    }
}

/// <summary>Arbeitszeit nachtragen (vergangener Tag): Datum, Start, Ende, optional Pause, Kommentar, Projekt.</summary>
public sealed class NachtragenDialog : Form
{
    readonly FluentDateEdit _day;
    readonly FluentTimeEdit _start, _end;
    readonly FluentMultilineEdit _comment;
    readonly FluentSearchCombo? _project;
    readonly CheckBox _withPause;
    readonly FluentTimeEdit _pauseStart, _pauseEnd;
    readonly Label _error;
    public DateTimeOffset Start { get; private set; }
    public DateTimeOffset End { get; private set; }
    public string Comment { get; private set; } = "";
    public long? ProjectId { get; private set; }
    public (DateTimeOffset Start, DateTimeOffset End)? Pause { get; private set; }

    public NachtragenDialog(Theme theme, IReadOnlyList<ProjectOption> projects, DateTime? preferDay = null)
    {
        Text = "Lupax Desktop – Arbeitszeit nachtragen";
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);
        BackColor = theme.Bg;
        ForeColor = theme.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        int contentW = S(380);

        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill, BackColor = theme.Bg };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, contentW));
        t.Controls.Add(new Label
        {
            Text = "Arbeitszeit nachtragen", AutoSize = true,
            Font = new Font("Segoe UI Semibold", 12.5f), ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 6),
        });
        t.Controls.Add(new Label
        {
            Text = "Vergangenen Tag mit Start, Ende und optional Pause erfassen – wie in Lupax.",
            AutoSize = true, MaximumSize = new Size(contentW, 0), ForeColor = theme.Muted, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 12), Tag = "muted",
        });

        t.Controls.Add(new Label { Text = "Datum", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) });
        _day = new FluentDateEdit(theme, preferDay ?? DateTime.Today.AddDays(-1))
        {
            Size = new Size(S(148), S(40)),
            MaxDate = DateTime.Today.AddDays(-1),
            Margin = new Padding(0, 0, 0, 8),
        };
        t.Controls.Add(_day);

        t.Controls.Add(new Label { Text = "Beginn", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) });
        _start = new FluentTimeEdit(theme, 8, 0) { Size = new Size(S(132), S(40)), Margin = new Padding(0, 0, 0, 8) };
        t.Controls.Add(_start);
        t.Controls.Add(new Label { Text = "Ende", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) });
        _end = new FluentTimeEdit(theme, 16, 45) { Size = new Size(S(132), S(40)), Margin = new Padding(0, 0, 0, 8) };
        t.Controls.Add(_end);

        _withPause = new CheckBox
        {
            Text = "Pause erfassen", AutoSize = true, Checked = true,
            ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 6),
        };
        t.Controls.Add(_withPause);
        var pauseRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8) };
        _pauseStart = new FluentTimeEdit(theme, 12, 0) { Size = new Size(S(100), S(36)), Margin = new Padding(0, 0, S(8), S(4)) };
        _pauseEnd = new FluentTimeEdit(theme, 12, 30) { Size = new Size(S(100), S(36)), Margin = new Padding(0, 0, 0, S(4)) };
        pauseRow.Controls.Add(_pauseStart);
        pauseRow.Controls.Add(new Label { Text = "–", AutoSize = true, ForeColor = theme.Muted, BackColor = theme.Bg, Margin = new Padding(0, S(10), S(8), 0) });
        pauseRow.Controls.Add(_pauseEnd);
        t.Controls.Add(pauseRow);
        _withPause.CheckedChanged += (_, _) => { pauseRow.Enabled = _withPause.Checked; };

        if (projects.Count > 0)
        {
            t.Controls.Add(new Label { Text = "Projekt", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) });
            _project = new FluentSearchCombo(theme) { Width = contentW, Height = S(34), Margin = new Padding(0, 0, 0, 8) };
            var items = new List<(long? Id, string Title)> { (null, "Kein Projekt") };
            foreach (var p in projects) items.Add((p.Id, p.Title));
            _project.SetItems(items, 1);
            t.Controls.Add(_project);
        }

        t.Controls.Add(new Label { Text = "Kommentar", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 4) });
        _comment = new FluentMultilineEdit(theme)
        {
            Width = contentW, Height = S(48),
            Margin = new Padding(0, 0, 0, 8),
        };
        t.Controls.Add(_comment);

        _error = new Label { AutoSize = true, Visible = false, MaximumSize = new Size(contentW, 0), ForeColor = theme.ErrorText, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8), Tag = "error" };
        t.Controls.Add(_error);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = true, BackColor = theme.Bg, Margin = new Padding(0, 8, 0, 0) };
        var cancel = new FluentButton(theme, "Abbrechen", primary: false) { Size = new Size(S(100), S(34)), DialogResult = DialogResult.Cancel, Margin = new Padding(S(8), 0, 0, S(4)) };
        var ok = new FluentButton(theme, "Speichern", primary: true) { Size = new Size(S(108), S(34)), Margin = new Padding(0, 0, 0, S(4)) };
        ok.Click += (_, _) =>
        {
            var day = _day.Value.Date;
            Start = Combine(day, _start.Hour, _start.Minute);
            End = Combine(day, _end.Hour, _end.Minute);
            if (End <= Start) { _error.Text = "Ende muss nach dem Beginn liegen."; _error.Visible = true; return; }
            if (Start.Date >= DateTime.Today) { _error.Text = "Bitte einen vergangenen Tag wählen."; _error.Visible = true; return; }
            Comment = _comment.Text.Trim();
            ProjectId = _project?.SelectedId;
            if (_withPause.Checked)
            {
                var ps = Combine(day, _pauseStart.Hour, _pauseStart.Minute);
                var pe = Combine(day, _pauseEnd.Hour, _pauseEnd.Minute);
                if (pe <= ps || ps < Start || pe > End)
                {
                    _error.Text = "Pause muss innerhalb von Beginn und Ende liegen.";
                    _error.Visible = true;
                    return;
                }
                Pause = (ps, pe);
            }
            else Pause = null;
            DialogResult = DialogResult.OK;
            Close();
        };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);
        t.Controls.Add(buttons);
        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = cancel;
        if (IsHandleCreated) Native.SetDarkTitleBar(Handle, theme.Dark);
        else HandleCreated += (_, _) => Native.SetDarkTitleBar(Handle, theme.Dark);
        Shown += (_, _) => { Activate(); _start.Focus(); };
    }

    static DateTimeOffset Combine(DateTime day, int hour, int minute)
    {
        var local = day.Date.AddHours(hour).AddMinutes(minute);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }
}

/// <summary>Bestätigung Löschen (Fluent, Hell/Dunkel).</summary>
public sealed class DeleteConfirmDialog : Form
{
    public DeleteConfirmDialog(Theme theme, string title, string message)
    {
        Text = "Lupax Desktop – " + title;
        AutoScaleMode = AutoScaleMode.None;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);
        BackColor = theme.Bg;
        ForeColor = theme.Text;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        int contentW = S(340);

        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill, BackColor = theme.Bg };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, contentW));
        t.Controls.Add(new Label
        {
            Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 12f),
            ForeColor = theme.Text, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 8),
        });
        t.Controls.Add(new Label
        {
            Text = message, AutoSize = true, MaximumSize = new Size(contentW, 0),
            ForeColor = theme.Muted, BackColor = theme.Bg, Margin = new Padding(0, 0, 0, 14), Tag = "muted",
        });
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = true, BackColor = theme.Bg };
        var no = new FluentButton(theme, "Abbrechen", primary: false) { Size = new Size(S(100), S(34)), DialogResult = DialogResult.No, Margin = new Padding(S(8), 0, 0, S(4)) };
        var yes = new FluentButton(theme, "Löschen", primary: false, destructive: true) { Size = new Size(S(100), S(34)), DialogResult = DialogResult.Yes, Margin = new Padding(0, 0, 0, S(4)) };
        buttons.Controls.Add(no);
        buttons.Controls.Add(yes);
        t.Controls.Add(buttons);
        Controls.Add(t);
        AcceptButton = yes;
        CancelButton = no;
        if (IsHandleCreated) Native.SetDarkTitleBar(Handle, theme.Dark);
        else HandleCreated += (_, _) => Native.SetDarkTitleBar(Handle, theme.Dark);
        Shown += (_, _) => { Activate(); no.Focus(); };
    }
}
