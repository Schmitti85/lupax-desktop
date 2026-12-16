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
/// Enter/Starten bestätigt, Esc bricht ab.
/// </summary>
sealed class StartWorkDialog : Form
{
    readonly NumericUpDown _hour, _minute;
    readonly ComboBox _project;
    readonly Label _error, _projectLabel;
    public DateTimeOffset? SelectedStart { get; private set; }
    /// <summary>null = Kein Projekt.</summary>
    public long? SelectedProjectId { get; private set; }

    public StartWorkDialog(Theme theme, IReadOnlyList<ProjectOption> projects, long? preferredProjectId)
    {
        Text = "Lupax Desktop – Arbeit starten";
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

        var now = DateTime.Now;
        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
        var title = new Label { Text = "Arbeit starten", AutoSize = true, Font = new Font("Segoe UI Semibold", 12f), Margin = new Padding(0, 0, 0, 6) };
        var intro = new Label
        {
            Text = "Startzeit und optional Projekt – wie in Lupax.\nDatum: heute, " + now.ToString("ddd dd.MM.yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE")),
            AutoSize = true, MaximumSize = new Size(300, 0), Margin = new Padding(0, 0, 0, 10), Tag = "muted",
        };
        var timeLabel = new Label { Text = "Beginn", AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 8) };
        var big = new Font("Segoe UI Semibold", 14f);
        _hour = new NumericUpDown { Minimum = 0, Maximum = 23, Value = now.Hour, Width = 64, Font = big, TextAlign = HorizontalAlignment.Center, Margin = new Padding(0) };
        var colon = new Label { Text = ":", AutoSize = true, Font = big, Margin = new Padding(4, 2, 4, 0) };
        _minute = new NumericUpDown { Minimum = 0, Maximum = 59, Value = now.Minute, Width = 64, Font = big, TextAlign = HorizontalAlignment.Center, Margin = new Padding(0) };
        var uhr = new Label { Text = "Uhr", AutoSize = true, Margin = new Padding(8, 8, 0, 0) };
        foreach (var n in new[] { _hour, _minute }) { n.ValueChanged += (_, _) => CheckStart(false); n.Enter += (_, _) => n.Select(0, n.Text.Length); }
        row.Controls.AddRange(new Control[] { _hour, colon, _minute, uhr });

        _projectLabel = new Label { Text = "Projekt", AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        _project = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 300,
            Margin = new Padding(0, 0, 0, 8),
        };
        _project.Items.Add(new ProjectChoice(null, "Kein Projekt"));
        int select = 0;
        for (int i = 0; i < projects.Count; i++)
        {
            var p = projects[i];
            _project.Items.Add(new ProjectChoice(p.Id, p.Title));
            if (preferredProjectId is long pref && p.Id == pref) select = i + 1;
        }
        _project.SelectedIndex = select;
        // Projektzeile ausblenden, wenn die Org keine Projekte hat
        bool showProject = projects.Count > 0;
        _projectLabel.Visible = showProject;
        _project.Visible = showProject;

        _error = new Label { AutoSize = true, MaximumSize = new Size(300, 0), Tag = "error", Visible = false, Margin = new Padding(0, 0, 0, 6) };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        var cancel = new Button { Text = "Abbrechen", AutoSize = true, DialogResult = DialogResult.Cancel, MinimumSize = new Size(90, 30) };
        var ok = new Button { Text = "Starten", AutoSize = true, MinimumSize = new Size(100, 30) };
        ok.Click += (_, _) => { if (CheckStart(true)) { DialogResult = DialogResult.OK; Close(); } };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(ok);

        foreach (Control c in new Control[] { title, intro, timeLabel, row, _projectLabel, _project, _error, buttons })
            t.Controls.Add(c);
        Controls.Add(t);
        AcceptButton = ok;
        CancelButton = cancel;
        ThemeApply.Dialog(this, theme);
        Shown += (_, _) => { Activate(); _hour.Focus(); };
    }

    bool CheckStart(bool final)
    {
        var today = DateTime.Today;
        var local = today.AddHours((int)_hour.Value).AddMinutes((int)_minute.Value);
        var start = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
        var err = LupaxApi.ValidateStart(start, DateTimeOffset.Now);
        _error.Text = err ?? "";
        _error.Visible = err != null;
        if (err == null && final)
        {
            SelectedStart = start;
            SelectedProjectId = (_project.SelectedItem as ProjectChoice)?.Id;
        }
        return err == null;
    }

    sealed class ProjectChoice
    {
        public long? Id { get; }
        public string Title { get; }
        public ProjectChoice(long? id, string title) { Id = id; Title = title; }
        public override string ToString() => Title;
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
