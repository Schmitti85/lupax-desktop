using Lupax.Core;

namespace LupaxDesktop;

/// <summary>Anmeldung mit E-Mail und Passwort. Prüft die Daten bei Lupax, erst dann wird gespeichert (verschlüsselt).</summary>
sealed class LoginDialog : Form
{
    readonly LupaxService _svc;
    readonly TextBox _email, _password;
    readonly Label _error;
    readonly Button _ok, _cancel;

    public LoginDialog(LupaxService svc, string? email, string? message, Theme theme)
    {
        _svc = svc;
        Text = "Lupax Desktop – Anmeldung";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 320));

        var title = new Label { Text = "Bei Lupax anmelden", AutoSize = true, Font = new Font("Segoe UI Semibold", 12f), Margin = new Padding(0, 0, 0, 6) };
        var intro = new Label
        {
            Text = "Melde dich mit deinem Lupax-Konto an. Das Passwort wird verschlüsselt und nur für dein Windows-Konto auf diesem PC gespeichert.",
            AutoSize = true, MaximumSize = new Size(320, 0), Margin = new Padding(0, 0, 0, 10), Tag = "muted",
        };
        var lEmail = new Label { Text = "E-Mail-Adresse", AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        _email = new TextBox { Dock = DockStyle.Fill, Text = email ?? "", Margin = new Padding(0, 0, 0, 8) };
        var lPw = new Label { Text = "Passwort", AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        _password = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true, Margin = new Padding(0, 0, 0, 6) };
        _error = new Label { AutoSize = true, MaximumSize = new Size(320, 0), Tag = "error", Text = message ?? "", Visible = !string.IsNullOrEmpty(message), Margin = new Padding(0, 0, 0, 8) };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 6, 0, 0), WrapContents = false };
        _cancel = new Button { Text = "Abbrechen", AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(90, 30) };
        _ok = new Button { Text = "Anmelden", AutoSize = true, MinimumSize = new Size(90, 30) };
        _ok.Click += async (_, _) => await TryLogin();
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_ok);

        foreach (Control c in new Control[] { title, intro, lEmail, _email, lPw, _password, _error, buttons }) t.Controls.Add(c);
        Controls.Add(t);
        AcceptButton = _ok;
        CancelButton = _cancel;
        ThemeApply.Dialog(this, theme);
        Shown += (_, _) => { Activate(); (string.IsNullOrEmpty(_email.Text) ? _email : _password).Focus(); };
    }

    async Task TryLogin()
    {
        var email = _email.Text.Trim();
        var pw = _password.Text;
        if (email.Length == 0 || pw.Length == 0) { ShowError("Bitte E-Mail-Adresse und Passwort eintragen."); return; }
        SetBusy(true);
        string? err;
        try { err = await _svc.SetCredentials(email, pw); }
        catch (Exception ex) { Log.Error(ex); err = "Anmeldung nicht möglich: " + ex.Message; }
        if (IsDisposed) return;
        SetBusy(false);
        if (err == null) { DialogResult = DialogResult.OK; Close(); return; }
        ShowError(err);
        _password.SelectAll();
        _password.Focus();
    }

    void ShowError(string s) { _error.Text = s; _error.Visible = true; }

    void SetBusy(bool busy)
    {
        _ok.Enabled = _email.Enabled = _password.Enabled = !busy;
        _ok.Text = busy ? "Prüfe …" : "Anmelden";
        UseWaitCursor = busy;
    }
}

/// <summary>Organisation für „Kommen“ wählen (wie „Organisation wählen“ im Widget).</summary>
sealed class OrgDialog : Form
{
    readonly LupaxService _svc;
    readonly ListBox _list;
    readonly Label _info;
    readonly Button _ok;
    public string? SelectedId { get; private set; }

    public OrgDialog(LupaxService svc, Theme theme)
    {
        _svc = svc;
        Text = "Lupax Desktop – Organisation";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        _info = new Label { Text = "Lade Organisationen …", AutoSize = true, MaximumSize = new Size(300, 0), Margin = new Padding(0, 0, 0, 8) };
        _list = new ListBox { Dock = DockStyle.Fill, Height = 140, IntegralHeight = false, Margin = new Padding(0, 0, 0, 8) };
        _list.DoubleClick += (_, _) => Accept();
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false };
        var cancel = new Button { Text = "Abbrechen", AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(90, 30) };
        _ok = new Button { Text = "Übernehmen", AutoSize = true, MinimumSize = new Size(90, 30), Enabled = false };
        _ok.Click += (_, _) => Accept();
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_ok);
        t.Controls.Add(_info);
        t.Controls.Add(_list);
        t.Controls.Add(buttons);
        Controls.Add(t);
        AcceptButton = _ok;
        CancelButton = cancel;
        ThemeApply.Dialog(this, theme);
        Shown += async (_, _) => await LoadOrgs();
    }

    async Task LoadOrgs()
    {
        try
        {
            var orgs = await _svc.GetOrganizations();
            if (IsDisposed) return;
            _list.Items.Clear();
            foreach (var o in orgs) _list.Items.Add(o);
            var cur = orgs.FindIndex(o => o.Id == _svc.OrgId);
            if (orgs.Count > 0) _list.SelectedIndex = cur >= 0 ? cur : 0;
            _info.Text = orgs.Count == 0 ? "Keine Organisation gefunden."
                : orgs.Count == 1 ? "Nur eine Organisation vorhanden."
                : "Für „Kommen“ verwenden:";
            _ok.Enabled = orgs.Count > 0;
        }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            _info.Text = "Organisationen konnten nicht geladen werden: " + LupaxApi.DescribeError(ex);
        }
    }

    void Accept()
    {
        if (_list.SelectedItem is Organization o) { SelectedId = o.Id; DialogResult = DialogResult.OK; Close(); }
    }
}

/// <summary>
/// „Arbeit starten“ wie die Lupax-Web-App: Startzeit (heute, nicht Zukunft) + optionales Projekt.
/// Fluent-Steuerung (Zeitfeld, Dropdown, Akzent-Buttons). Enter/Starten, Esc/Abbrechen.
/// </summary>
public sealed class StartWorkDialog : Form
{
    readonly Theme _th;
    readonly FluentTimeEdit _time;
    readonly FluentSearchCombo? _project;
    readonly Label _error;
    readonly FluentButton _ok, _cancel;
    public DateTimeOffset? SelectedStart { get; private set; }
    /// <summary>null = Kein Projekt.</summary>
    public long? SelectedProjectId { get; private set; }

    public StartWorkDialog(Theme theme, IReadOnlyList<ProjectOption> projects, long? preferredProjectId)
    {
        _th = theme;
        Text = "Lupax Desktop – Arbeit starten";
        // Kein AutoScaleMode.Dpi: Größen bereits über DeviceDpi/LogicalToDeviceUnits –
        // sonst doppelte Skalierung und abgeschnittene Chips bei 125/150 %.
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

        // Per-monitor DPI (Handle ggf. noch nicht da → System-DPI / Primary)
        float dpi = DeviceDpi / 96f;
        int S(int v) => (int)Math.Round(v * dpi);
        int contentW = S(360);

        var now = DateTime.Now;
        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, contentW));
        t.BackColor = theme.Bg;

        var title = new Label
        {
            Text = "Arbeit starten", AutoSize = true,
            Font = new Font("Segoe UI Semibold", 12.5f),
            ForeColor = theme.Text, BackColor = theme.Bg,
            Margin = new Padding(0, 0, 0, 6),
        };
        var intro = new Label
        {
            Text = "Startzeit und optional Projekt – wie in Lupax.\nDatum: heute, " + now.ToString("ddd dd.MM.yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE")),
            AutoSize = true, MaximumSize = new Size(contentW, 0),
            ForeColor = theme.Muted, BackColor = theme.Bg,
            Margin = new Padding(0, 0, 0, 12), Tag = "muted",
        };
        var timeLabel = new Label
        {
            Text = "Beginn", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg,
            Margin = new Padding(0, 0, 0, 4),
        };

        // Chip-Höhe großzügig: Text + AA-Rand dürfen nicht abgeschnitten werden
        int timeH = S(40), chipH = S(30), chipGap = S(8);
        _time = new FluentTimeEdit(theme, now.Hour, now.Minute)
        {
            Size = new Size(S(132), timeH),
            Location = new Point(0, 0),
            Margin = Padding.Empty,
        };
        _time.ValueChanged += (_, _) => CheckStart(false);

        var uhr = new Label
        {
            Text = "Uhr", AutoSize = true, ForeColor = theme.Muted, BackColor = theme.Bg,
        };
        var timeRow = new Panel
        {
            Size = new Size(contentW, timeH),
            BackColor = theme.Bg,
            Margin = new Padding(0, 0, 0, S(6)),
        };
        timeRow.Controls.Add(_time);
        timeRow.Controls.Add(uhr);
        // „Uhr“ vertikal zur Zeitfeld-Mitte ausrichten (nach PreferredSize)
        uhr.Location = new Point(_time.Right + S(10), Math.Max(0, (_time.Height - uhr.PreferredHeight) / 2));

        // Feste Zeilenhöhe (kein AutoSize-Clipping am unteren Chip-Rand)
        var chips = new FlowLayoutPanel
        {
            AutoSize = false,
            Size = new Size(contentW, chipH + S(4)),
            WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight,
            BackColor = theme.Bg,
            Margin = new Padding(0, 0, 0, S(10)),
            Padding = new Padding(0, S(2), 0, S(2)),
        };
        // ASCII-Minus (kein U+2212), gleiche Höhe/Abstände, linksbündig unter dem Zeitfeld
        FluentChip MakeChip(string text, int width)
        {
            var c = new FluentChip(theme, text)
            {
                Size = new Size(width, chipH),
                MinimumSize = new Size(width, chipH),
                Margin = new Padding(0, 0, chipGap, 0),
                Anchor = AnchorStyles.Left | AnchorStyles.Top,
            };
            return c;
        }
        var chipNow = MakeChip("Jetzt", S(64));
        var chip15 = MakeChip("-15 min", S(80));
        var chip30 = MakeChip("-30 min", S(80));
        chip30.Margin = new Padding(0); // letzter Chip ohne Extra-Abstand
        chipNow.Click += (_, _) =>
        {
            var n = DateTime.Now;
            _time.SetTime(n.Hour, n.Minute);
            CheckStart(false);
        };
        chip15.Click += (_, _) => ApplyOffsetMinutes(-15);
        chip30.Click += (_, _) => ApplyOffsetMinutes(-30);
        chips.Controls.Add(chipNow);
        chips.Controls.Add(chip15);
        chips.Controls.Add(chip30);

        bool showProject = projects.Count > 0;
        Label? projectLabel = null;
        if (showProject)
        {
            projectLabel = new Label
            {
                Text = "Projekt", AutoSize = true, ForeColor = theme.Text, BackColor = theme.Bg,
                Margin = new Padding(0, 2, 0, 4),
            };
            _project = new FluentSearchCombo(theme)
            {
                Width = contentW,
                Height = S(34),
                Margin = new Padding(0, 0, 0, 10),
            };
            var items = new List<(long? Id, string Title)> { (null, "Kein Projekt") };
            foreach (var p in projects) items.Add((p.Id, p.Title));
            long? prefer = preferredProjectId is long pref && projects.Any(p => p.Id == pref) ? preferredProjectId : null;
            _project.SetItems(items, prefer);
        }

        _error = new Label
        {
            AutoSize = true, MaximumSize = new Size(contentW, 0), Tag = "error",
            ForeColor = theme.ErrorText, BackColor = theme.Bg,
            Visible = false, Margin = new Padding(0, 0, 0, 8),
        };

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft, AutoSize = true,
            Dock = DockStyle.Fill, WrapContents = false, BackColor = theme.Bg,
            Margin = new Padding(0, 8, 0, 0),
        };
        int btnH = S(34);
        _cancel = new FluentButton(theme, "Abbrechen", primary: false)
        {
            Size = new Size(S(100), btnH),
            DialogResult = DialogResult.Cancel,
            Margin = new Padding(S(8), 0, 0, 0),
        };
        _ok = new FluentButton(theme, "Starten", primary: true)
        {
            Size = new Size(S(108), btnH),
            Margin = new Padding(0),
        };
        _ok.Click += (_, _) => { if (CheckStart(true)) { DialogResult = DialogResult.OK; Close(); } };
        buttons.Controls.Add(_cancel);
        buttons.Controls.Add(_ok);

        t.Controls.Add(title);
        t.Controls.Add(intro);
        t.Controls.Add(timeLabel);
        t.Controls.Add(timeRow);
        t.Controls.Add(chips);
        if (projectLabel != null && _project != null)
        {
            t.Controls.Add(projectLabel);
            t.Controls.Add(_project);
        }
        t.Controls.Add(_error);
        t.Controls.Add(buttons);
        Controls.Add(t);

        AcceptButton = _ok;
        CancelButton = _cancel;
        // Titelzeile dunkel (DWM) + Farben ohne Standard-NumericUpDown/ComboBox
        if (IsHandleCreated) Native.SetDarkTitleBar(Handle, theme.Dark);
        else HandleCreated += (_, _) => Native.SetDarkTitleBar(Handle, theme.Dark);
        Shown += (_, _) => { Activate(); _time.Focus(); };
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); e.Handled = true; }
            else if (e.KeyCode == Keys.Enter && !e.Handled) { if (CheckStart(true)) { DialogResult = DialogResult.OK; Close(); } e.Handled = true; }
        };
    }

    void ApplyOffsetMinutes(int delta)
    {
        var n = DateTime.Now.AddMinutes(delta);
        if (n.Date < DateTime.Today) n = DateTime.Today; // nicht gestern
        _time.SetTime(n.Hour, n.Minute);
        CheckStart(false);
    }

    bool CheckStart(bool final)
    {
        var today = DateTime.Today;
        var local = today.AddHours(_time.Hour).AddMinutes(_time.Minute);
        var start = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
        var err = LupaxApi.ValidateStart(start, DateTimeOffset.Now);
        _error.Text = err ?? "";
        _error.Visible = err != null;
        if (err == null && final)
        {
            SelectedStart = start;
            SelectedProjectId = _project?.SelectedId;
        }
        return err == null;
    }
}

/// <summary>Kleines Hinweis-Popup (Hell/Dunkel) mit vollständigem, umbrochenem Text und „OK“. Enter/Esc schließen.</summary>
sealed class MessagePopup : Form
{
    readonly Form? _anchor;

    public MessagePopup(Theme theme, string title, string text, bool warn, Form? anchor, string? yesText = null, string noText = "Später")
    {
        _anchor = anchor != null && anchor.Visible ? anchor : null;
        Text = "Lupax Desktop – " + title;
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16, 14, 16, 12);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        // Segoe Fluent Icons / MDL2: E946 = Info, E7BA = Warnung
        var icon = new Label { Text = warn ? "\uE7BA" : "\uE946", Font = new Font(FluentIcons.FontFamily, 20f), AutoSize = true, Margin = new Padding(0, 2, 12, 0) };
        var head = new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(0, 0, 0, 4) };
        var body = new Label { Text = text, AutoSize = true, MaximumSize = new Size(320, 0), UseMnemonic = false, Margin = new Padding(0, 0, 0, 8) };
        var ok = new Button { Text = yesText ?? "OK", AutoSize = true, MinimumSize = new Size(88, 30), DialogResult = yesText != null ? DialogResult.Yes : DialogResult.OK, Margin = new Padding(0) };
        t.Controls.Add(icon, 0, 0);
        t.SetRowSpan(icon, 2);
        t.Controls.Add(head, 1, 0);
        t.Controls.Add(body, 1, 1);
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0) };
        Button? no = yesText != null ? new Button { Text = noText, AutoSize = true, MinimumSize = new Size(88, 30), DialogResult = DialogResult.No, Margin = new Padding(8, 0, 0, 0) } : null;
        if (no != null) buttons.Controls.Add(no);
        buttons.Controls.Add(ok);
        t.Controls.Add(buttons, 1, 2);
        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = (IButtonControl?)no ?? ok;
        ThemeApply.Dialog(this, theme);
        icon.ForeColor = warn ? theme.Warn : theme.In;
        Shown += (_, _) => { Activate(); ok.Focus(); };
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        // Über dem Mini-Fenster zentrieren, sonst unten rechts beim Tray.
        Rectangle wa;
        Point p;
        if (_anchor != null)
        {
            wa = Screen.FromControl(_anchor).WorkingArea;
            var b = _anchor.Bounds;
            p = new Point(b.Left + (b.Width - Width) / 2, b.Top + Math.Max(0, (b.Height - Height) / 3));
        }
        else
        {
            wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int m = (int)Math.Round(12 * DeviceDpi / 96f);
            p = new Point(wa.Right - Width - m, wa.Bottom - Height - m);
        }
        p.X = Math.Max(wa.Left, Math.Min(p.X, wa.Right - Width));
        p.Y = Math.Max(wa.Top, Math.Min(p.Y, wa.Bottom - Height));
        Location = p;
    }
}

/// <summary>Eigene Soll-Arbeitszeit in Stunden (z. B. 7,5).</summary>
sealed class DailyTargetDialog : Form
{
    readonly NumericUpDown _hours;
    public int Minutes { get; private set; }

    public DailyTargetDialog(Theme theme, int currentMinutes)
    {
        Text = "Lupax Desktop – Soll-Arbeitszeit";
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.75f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }

        double h = Math.Clamp(currentMinutes / 60.0, 1, 24);
        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 280));
        var title = new Label { Text = "Soll-Arbeitszeit", AutoSize = true, Font = new Font("Segoe UI Semibold", 12f), Margin = new Padding(0, 0, 0, 6) };
        var intro = new Label
        {
            Text = "Tagesziel in Stunden (1–24). Wird genutzt, wenn Lupax kein Soll liefert.",
            AutoSize = true, MaximumSize = new Size(280, 0), Margin = new Padding(0, 0, 0, 10), Tag = "muted",
        };
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6) };
        _hours = new NumericUpDown
        {
            Minimum = 1, Maximum = 24, DecimalPlaces = 1, Increment = 0.5m,
            Value = (decimal)Math.Round(h * 2) / 2m,
            Width = 80, Font = new Font("Segoe UI Semibold", 14f), TextAlign = HorizontalAlignment.Center,
        };
        var uhr = new Label { Text = "Stunden pro Tag", AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
        row.Controls.AddRange(new Control[] { _hours, uhr });

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        var cancel = new Button { Text = "Abbrechen", AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(90, 30) };
        var ok = new Button { Text = "Übernehmen", AutoSize = true, DialogResult = DialogResult.OK, MinimumSize = new Size(100, 30) };
        ok.Click += (_, _) => { Minutes = DailyProgress.ClampTargetMinutes((int)Math.Round((double)_hours.Value * 60)); };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        foreach (Control c in new Control[] { title, intro, row, buttons }) t.Controls.Add(c);
        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = cancel;
        Minutes = DailyProgress.ClampTargetMinutes(currentMinutes);
        ThemeApply.Dialog(this, theme);
        Shown += (_, _) => { Activate(); _hours.Focus(); };
    }
}
