using Lupax.Core;

namespace LupaxDesktop;

/// <summary>
/// Tray-Anwendung: Symbol neben der Uhr, Rechtsklick-Menü, Mini-Fenster, Aktualisierung alle 60 s.
/// Alles läuft auf dem UI-Thread (async/await), Netzwerk-Aufrufe serialisiert LupaxService.
/// </summary>
sealed class TrayApp : ApplicationContext
{
    public AppStore Store { get; }
    readonly LupaxService _svc;
    readonly NotifyIcon _tray;
    readonly ContextMenuStrip _menu;
    readonly MiniWindow _win;
    readonly System.Windows.Forms.Timer _refreshTimer;
    readonly System.Windows.Forms.Timer _tickTimer;
    readonly Icon _icoIn, _icoBreak, _icoOut, _icoOffline;
    readonly ToolStripMenuItem _miThemeSystem, _miThemeLight, _miThemeDark, _miTheme;
    readonly ToolStripMenuItem _miBreak, _miStartAt;
    readonly ToolStripMenuItem _miToggle, _miShow, _miTop, _miCompact, _miAutostart, _miOrg, _miCreds, _miRefresh, _miAutoUpdate, _miVersion, _miExit;
    readonly RegisteredWaitHandle? _showWait;

    // ---- Zustand für das Fenster
    public AppState State { get; private set; } = new();
    public WeekData? Week { get; private set; }
    public bool WeekFromCache { get; private set; }
    public bool WeekLoading { get; private set; }
    public int WeekOffset { get; private set; }
    public bool Busy { get; private set; }
    /// <summary>Welche Anfrage läuft: "toggle" (Kommen/Gehen) oder "break" (Pause).</summary>
    public string? BusyKind { get; private set; }
    public bool Refreshing { get; private set; }
    public DateTime? LastOk { get; private set; }
    string? _flash; bool _flashWarn; DateTime _flashUntil;
    public string? Flash => _flash != null && DateTime.Now < _flashUntil ? _flash : null;
    public bool FlashWarn => _flashWarn;
    public bool AlwaysOnTop => Store.Settings.AlwaysOnTop;
    public bool CompactMode => Store.Settings.CompactMode;
    public string ThemeMode => ThemeModes.Normalize(Store.Settings.ThemeMode);
    public Theme CurrentTheme => Theme.For(ThemeMode);
    public bool NeedsSetup => !_svc.HasCredentials;

    DateTime _lastAccount = DateTime.MinValue, _lastWeekLoad = DateTime.MinValue, _windowHiddenAt = DateTime.MinValue;
    DateTime _lastDeactivatedAt = DateTime.MinValue;
    bool _refreshAgain, _refreshAgainFull, _loginOpen, _authPrompted, _exiting;
    int _weekReq;
    string _lastTip = "";
    Icon? _lastIcon;

    public TrayApp(AppStore store, LupaxService svc, EventWaitHandle showEvent, bool autostart, bool updated = false)
    {
        Store = store;
        _svc = svc;
        Autostart.FixPathIfNeeded();

        _icoIn = TrayIcons.Make(ColorTranslator.FromHtml("#16a34a"), false);
        _icoBreak = TrayIcons.Make(ColorTranslator.FromHtml("#f59e0b"), false);
        _icoOut = TrayIcons.Make(ColorTranslator.FromHtml("#6b7280"), false);
        _icoOffline = TrayIcons.Make(ColorTranslator.FromHtml("#9ca3af"), true);

        _menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        _miToggle = new ToolStripMenuItem("Kommen", null, (_, _) => _ = ToggleAsync()) { Font = new Font(SystemFonts.MenuFont ?? Control.DefaultFont, FontStyle.Bold) };
        _miBreak = new ToolStripMenuItem("Pause starten", null, (_, _) => _ = ToggleBreakAsync());
        _miStartAt = new ToolStripMenuItem("Kommen mit Startzeit …", null, (_, _) => _ = ClockInWithStartAsync());
        _miShow = new ToolStripMenuItem("Fenster anzeigen", null, (_, _) => ShowWindow());
        _miTop = new ToolStripMenuItem("Immer im Vordergrund", null, (_, _) => SetAlwaysOnTop(!AlwaysOnTop));
        _miCompact = new ToolStripMenuItem("Kompaktmodus", null, (_, _) => SetCompactMode(!CompactMode));
        _miAutostart = new ToolStripMenuItem("Mit Windows starten", null, (_, _) => ToggleAutostart());
        _miOrg = new ToolStripMenuItem("Organisation wählen …", null, (_, _) => ChooseOrganization());
        _miCreds = new ToolStripMenuItem("Zugangsdaten ändern …", null, (_, _) => OpenLogin(null));
        // Daten werden automatisch jede Minute geladen (im Fenster zusätzlich F5); der Menüpunkt aktualisiert die App selbst.
        _miRefresh = new ToolStripMenuItem("Nach Updates suchen …", null, (_, _) => _ = CheckForUpdatesAsync(false));
        _miAutoUpdate = new ToolStripMenuItem("Automatisch nach Updates suchen", null, (_, _) => { Store.Settings.AutoUpdateCheck = !Store.Settings.AutoUpdateCheck; Store.SaveSettings(); });
        _miVersion = new ToolStripMenuItem("Lupax Desktop v" + SelfUpdate.CurrentText) { Enabled = false };
        _miExit = new ToolStripMenuItem("Beenden", null, (_, _) => Exit());
        _miThemeSystem = new ToolStripMenuItem("System", null, (_, _) => SetThemeMode(ThemeModes.System)) { Tag = "radio" };
        _miThemeLight = new ToolStripMenuItem("Hell", null, (_, _) => SetThemeMode(ThemeModes.Light)) { Tag = "radio" };
        _miThemeDark = new ToolStripMenuItem("Dunkel", null, (_, _) => SetThemeMode(ThemeModes.Dark)) { Tag = "radio" };
        _miTheme = new ToolStripMenuItem("Darstellung");
        _miTheme.DropDownItems.AddRange(new ToolStripItem[] { _miThemeSystem, _miThemeLight, _miThemeDark });
        if (_miTheme.DropDown is ToolStripDropDownMenu themeDd) { themeDd.ShowImageMargin = false; themeDd.ShowCheckMargin = true; }
        _menu.Items.AddRange(new ToolStripItem[]
        {
            _miToggle, _miStartAt, _miBreak, _miShow, new ToolStripSeparator(), _miTop, _miCompact, _miAutostart, _miTheme, new ToolStripSeparator(),
            _miOrg, _miCreds, new ToolStripSeparator(), _miRefresh, _miAutoUpdate, _miVersion, new ToolStripSeparator(), _miExit,
        });
        _menu.Opening += (_, _) => UpdateMenu();

        _tray = new NotifyIcon { Icon = _icoOut, Text = "Lupax", ContextMenuStrip = _menu, Visible = true };
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ToggleWindow(); };
        _tray.BalloonTipClicked += (_, _) => ShowWindow();

        _win = new MiniWindow(this);
        _ = _win.Handle; // Fenster-Handle anlegen (für BeginInvoke aus dem Hintergrund)
        _win.VisibleChanged += (_, _) => { if (!_win.Visible) _windowHiddenAt = DateTime.Now; };

        _showWait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) =>
        {
            try { if (!_exiting && _win.IsHandleCreated) _win.BeginInvoke(new Action(ShowWindow)); } catch { }
        }, null, -1, false);

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _refreshTimer.Tick += (_, _) => _ = RefreshAsync(false);
        _refreshTimer.Start();

        _tickTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _tickTimer.Tick += (_, _) => OnTick();
        _tickTimer.Start();

        // Gespeicherten Stand sofort zeigen, dann laden.
        State = new AppState { NeedsSetup = !_svc.HasCredentials, Status = store.Cache.Status, Overtime = store.Cache.Overtime, SavedAt = store.Cache.SavedAt };
        Week = _svc.CachedWeek(0);
        WeekFromCache = Week != null;
        UpdateTray();

        bool showAtStart = !autostart || (Store.Settings.AlwaysOnTop && Store.Settings.ShowWindowOnStart);
        _win.BeginInvoke(new Action(async () =>
        {
            try
            {
                if (showAtStart) ShowWindow();
                if (updated) _tray.ShowBalloonTip(5000, "Lupax", "Lupax Desktop wurde auf Version " + SelfUpdate.CurrentText + " aktualisiert.", ToolTipIcon.Info);
                if (!_svc.HasCredentials) OpenLogin(null);
                await RefreshAsync(true);
                // Einmal am Tag still nach Updates suchen (Popup nur, wenn es eins gibt)
                var todayKey = DateTime.Now.ToString("yyyy-MM-dd");
                if (Store.Settings.AutoUpdateCheck && Store.Settings.LastUpdateCheck != todayKey)
                {
                    await Task.Delay(TimeSpan.FromSeconds(15));
                    Store.Settings.LastUpdateCheck = todayKey;
                    Store.SaveSettings();
                    await CheckForUpdatesAsync(true);
                }
            }
            catch (Exception ex) { Log.Error(ex); }
        }));
    }

    // ------------------------------------------------------------ Aktualisieren

    public async Task RefreshAsync(bool full)
    {
        if (Refreshing) { _refreshAgain = true; _refreshAgainFull |= full; return; }
        Refreshing = true;
        _win.UpdateView();
        try
        {
            if (!_svc.HasCredentials)
            {
                State = new AppState { NeedsSetup = true };
                return;
            }
            bool withAccount = full || DateTime.Now - _lastAccount > TimeSpan.FromMinutes(5);
            var st = await _svc.LoadState(withAccount);
            State = st;
            if (!st.Offline && st.Error == null)
            {
                LastOk = DateTime.Now;
                _authPrompted = false;
                if (withAccount) _lastAccount = DateTime.Now;
            }
            UpdateTray();
            _win.UpdateView();
            if (st.AuthFailed) PromptLoginAfterAuthFailure();
            else if (!st.Offline && (full || _win.Visible || DateTime.Now - _lastWeekLoad > TimeSpan.FromMinutes(5)))
                await LoadWeekAsync(WeekOffset, force: full || WeekOffset == 0);
        }
        catch (Exception ex) { Log.Error(ex); }
        finally
        {
            Refreshing = false;
            UpdateTray();
            _win.UpdateView();
            if (_refreshAgain)
            {
                var f = _refreshAgainFull;
                _refreshAgain = _refreshAgainFull = false;
                _ = RefreshAsync(f);
            }
        }
    }

    /// <summary>Woche anzeigen: sofort aus dem Speicher, bei Bedarf im Hintergrund nachladen.</summary>
    async Task LoadWeekAsync(int offset, bool force)
    {
        offset = Format.ClampOffset(offset);
        WeekOffset = offset;
        var cached = _svc.CachedWeek(offset);
        int req = ++_weekReq;
        Week = cached;
        WeekFromCache = cached != null;
        long age = cached == null ? long.MaxValue : Js.NowMs - cached.FetchedAt;
        // Vergangene Wochen ändern sich kaum: 1 Stunde aus dem Speicher. Aktuelle Woche: höchstens 60 s alt.
        bool stale = cached == null || force || (offset == 0 ? age > 60_000 : age > 3_600_000);
        WeekLoading = stale;
        _win.UpdateView();
        if (!stale || !_svc.HasCredentials) { WeekLoading = false; return; }
        try
        {
            var (w, fromCache) = await _svc.LoadWeek(offset);
            if (req != _weekReq) return; // inzwischen weitergeblättert
            if (w != null) { Week = w; WeekFromCache = fromCache; }
            if (!fromCache && offset == 0) _lastWeekLoad = DateTime.Now;
        }
        catch (Exception ex) { Log.Error(ex); }
        finally
        {
            if (req == _weekReq) { WeekLoading = false; _win.UpdateView(); }
        }
    }

    public void PrevWeek() { if (WeekOffset > -Format.MaxBackWeeks) _ = LoadWeekAsync(WeekOffset - 1, false); }
    public void NextWeek() { if (WeekOffset < 0) _ = LoadWeekAsync(WeekOffset + 1, false); }
    public void TodayWeek() { if (WeekOffset != 0) _ = LoadWeekAsync(0, false); }

    void OnTick()
    {
        if (_flash != null && DateTime.Now >= _flashUntil) { _flash = null; _win.UpdateView(); }
        if (_win.Visible) _win.Invalidate();
        UpdateTooltip();
    }

    // ------------------------------------------------------------ Kommen / Gehen

    public async Task ToggleAsync()
    {
        if (Busy) return;
        if (!_svc.HasCredentials) { OpenLogin(null); return; }
        Busy = true;
        BusyKind = "toggle";
        UpdateTray();
        _win.UpdateView();
        string? hint = null;
        try
        {
            var r = await _svc.Toggle();
            if (r.Status != null) State = new AppState { Status = r.Status, Overtime = State.Overtime, SavedAt = Js.NowMs };
            if (r.Ok)
            {
                SetFlash(r.Message, false);
                _tray.ShowBalloonTip(4000, "Lupax", r.Message, ToolTipIcon.Info);
                // Sofort gepatchte Woche anzeigen (seit … → HH:mm–HH:mm), dann im Hintergrund neu laden.
                WeekOffset = 0;
                Week = _svc.CachedWeek(0) ?? Week;
                WeekFromCache = Week != null;
            }
            else if (!r.AuthFailed) hint = r.Message;   // Hinweise/Fehler als Popup statt abgeschnitten in der Statuszeile
            if (r.AuthFailed) PromptLoginAfterAuthFailure();
            WeekOffset = 0;
        }
        catch (Exception ex) { Log.Error(ex); hint = "Nicht umgeschaltet: " + ex.Message; }
        finally
        {
            Busy = false;
            BusyKind = null;
            UpdateTray();
            _win.UpdateView();
        }
        var refresh = RefreshAsync(true);
        if (hint != null) ShowHint(hint);
        await refresh;
    }

    bool _startDialogOpen;

    /// <summary>„Kommen mit Startzeit …“: Dialog, dann Einstempeln mit der gewählten Uhrzeit.</summary>
    public async Task ClockInWithStartAsync()
    {
        if (Busy || _startDialogOpen) return;
        if (!_svc.HasCredentials) { OpenLogin(null); return; }
        if (State.Status?.StampedIn == true) return;
        DateTimeOffset? start;
        _startDialogOpen = true;
        try
        {
            using var dlg = new StartTimeDialog(CurrentTheme);
            start = WithWindowHeld(() => dlg.ShowDialog(_win.Visible ? _win : null)) == DialogResult.OK ? dlg.SelectedStart : null;
        }
        finally { _startDialogOpen = false; }
        if (start == null) return;
        Busy = true;
        BusyKind = "toggle";
        UpdateTray();
        _win.UpdateView();
        string? hint = null;
        try
        {
            var r = await _svc.ClockInAt(start.Value);
            if (r.Status != null) State = new AppState { Status = r.Status, Overtime = State.Overtime, SavedAt = Js.NowMs };
            if (r.Ok)
            {
                SetFlash(r.Message, false);
                _tray.ShowBalloonTip(4000, "Lupax", r.Message, ToolTipIcon.Info);
                WeekOffset = 0;
                Week = _svc.CachedWeek(0) ?? Week;
                WeekFromCache = Week != null;
            }
            else if (!r.AuthFailed) hint = r.Message;   // Hinweise/Fehler als Popup statt abgeschnitten in der Statuszeile
            if (r.AuthFailed) PromptLoginAfterAuthFailure();
            WeekOffset = 0;
        }
        catch (Exception ex) { Log.Error(ex); hint = "Nicht eingestempelt: " + ex.Message; }
        finally
        {
            Busy = false;
            BusyKind = null;
            UpdateTray();
            _win.UpdateView();
        }
        var refresh = RefreshAsync(true);
        if (hint != null) ShowHint(hint);
        await refresh;
    }

    /// <summary>Pause starten bzw. beenden (nur eingestempelt).</summary>
    public async Task ToggleBreakAsync()
    {
        if (Busy) return;
        if (!_svc.HasCredentials) { OpenLogin(null); return; }
        if (State.Status?.StampedIn != true) return;
        Busy = true;
        BusyKind = "break";
        UpdateTray();
        _win.UpdateView();
        string? hint = null;
        try
        {
            var r = await _svc.ToggleBreak();
            if (r.Status != null) State = new AppState { Status = r.Status, Overtime = State.Overtime, SavedAt = Js.NowMs };
            if (r.Ok) { SetFlash(r.Message, false); _tray.ShowBalloonTip(4000, "Lupax", r.Message, ToolTipIcon.Info); }
            else if (!r.AuthFailed) hint = r.Message;   // Hinweise/Fehler als Popup statt abgeschnitten in der Statuszeile
            if (r.AuthFailed) PromptLoginAfterAuthFailure();
        }
        catch (Exception ex) { Log.Error(ex); hint = "Pause nicht umgeschaltet: " + ex.Message; }
        finally
        {
            Busy = false;
            BusyKind = null;
            UpdateTray();
            _win.UpdateView();
        }
        var refresh = RefreshAsync(true);
        if (hint != null) ShowHint(hint);
        await refresh;
    }

    void SetFlash(string msg, bool warn)
    {
        _flash = msg; _flashWarn = warn; _flashUntil = DateTime.Now.AddSeconds(warn ? 15 : 8);
    }

    bool _hintOpen, _updating;

    /// <summary>Ja/Nein-Popup (Ja = yesText).</summary>
    bool AskYesNo(string title, string text, string yesText, string noText = "Später")
    {
        if (_hintOpen) return false;
        _hintOpen = true;
        try
        {
            using var dlg = new MessagePopup(CurrentTheme, title, text, false, _win.Visible ? _win : null, yesText, noText);
            return WithWindowHeld(() => dlg.ShowDialog(_win.Visible ? _win : null)) == DialogResult.Yes;
        }
        finally { _hintOpen = false; }
    }

    /// <summary>„Nach Updates suchen“: GitHub Releases von Schmitti85/lupax-desktop. quiet = nur melden, wenn es ein Update gibt.</summary>
    public async Task CheckForUpdatesAsync(bool quiet)
    {
        if (_updating || _exiting) return;
        _updating = true;
        string? newExe = null;
        try
        {
            var current = SelfUpdate.Current;
            using var client = new UpdateClient(current);
            var res = await client.CheckAsync(current);
            if (res.Kind != UpdateCheckKind.Available || res.Info == null)
            {
                if (!quiet)
                    ShowHint(res.Message, res.Kind == UpdateCheckKind.Error, "Updates");
                return;
            }
            var info = res.Info;
            var notes = UpdateLogic.ShortNotes(info.Notes);
            var text = res.Message + " Jetzt aktualisieren?" + (notes != null ? "\n\nNeu in dieser Version:\n" + notes : "") +
                       "\n\nDie App lädt die neue Version herunter, ersetzt sich selbst und startet neu.";
            if (!AskYesNo("Update verfügbar", text, "Jetzt aktualisieren")) return;
            _tray.ShowBalloonTip(3000, "Lupax", "Version " + UpdateLogic.Show(info.Version) + " wird heruntergeladen …", ToolTipIcon.Info);
            SetFlash("Update wird heruntergeladen …", false);
            _win.UpdateView();
            newExe = await client.DownloadAsync(info, Path.Combine(Path.GetTempPath(), "Lupax Desktop Update"));
            SelfUpdate.ReplaceAndRestart(newExe);
            newExe = null;
            Exit();
        }
        catch (Exception ex)
        {
            Log.Error(ex);
            var why = ex is InvalidDataException ? ex.Message
                : ex is UnauthorizedAccessException or IOException ? "Die Programmdatei konnte nicht ersetzt werden (" + ex.Message + "). Liegt die EXE in einem geschützten Ordner?"
                : ex is HttpRequestException or TaskCanceledException ? "Der Download ist fehlgeschlagen. Bitte Internetverbindung prüfen und später erneut versuchen."
                : ex.Message;
            ShowHint("Update nicht installiert: " + why, true, "Updates");
        }
        finally
        {
            _updating = false;
            if (newExe != null) { try { File.Delete(newExe); } catch { } }
        }
    }

    /// <summary>Hinweis/Fehler als Popup (vollständiger Text). Hinweise mit Info-Symbol, Fehler mit Warnsymbol.</summary>
    public void ShowHint(string message, bool? warn = null, string? title = null)
    {
        if (_hintOpen) return;
        bool w = warn ?? !(message.Contains("bitte kurz warten") || message.StartsWith("Bereits eingestempelt"));
        if (title == null && message.StartsWith("Pause")) title = "Pause";
        else if (title == null && (message.StartsWith("Nicht eingestempelt") || message.StartsWith("Bereits eingestempelt"))) title = "Kommen";
        else if (title == null && message.StartsWith("Nicht ausgestempelt")) title = "Gehen";
        else if (title == null && message.StartsWith("Nicht umgeschaltet")) title = "Kommen / Gehen";
        title ??= "Hinweis";
        _hintOpen = true;
        try
        {
            using var dlg = new MessagePopup(CurrentTheme, title, message, w, _win.Visible ? _win : null);
            WithWindowHeld(() => dlg.ShowDialog(_win.Visible ? _win : null));
        }
        catch (Exception ex) { Log.Error(ex); }
        finally { _hintOpen = false; }
    }

    /// <summary>Mini-Fenster bleibt offen, solange ein Dialog davor liegt; danach bekommt es den Fokus zurück.</summary>
    T WithWindowHeld<T>(Func<T> f)
    {
        bool wasVisible = _win.Visible;
        _win.HoldOpen++;
        try { return f(); }
        finally
        {
            _win.HoldOpen--;
            if (wasVisible && _win.Visible) { try { _win.Activate(); } catch { } }
        }
    }

    // ------------------------------------------------------------ Tray

    public string StatusLine(out bool stampedIn, out bool onBreak)
    {
        var st = State.Status;
        stampedIn = st?.StampedIn == true;
        onBreak = stampedIn && st!.OnBreak;
        if (NeedsSetup) return "Bitte anmelden";
        if (st == null) return State.Offline ? "Lupax nicht erreichbar" : "Lupax";
        if (!st.StampedIn) return "Nicht eingestempelt";
        return st.OnBreak ? "Pause" : "Eingestempelt";
    }

    void UpdateTray()
    {
        var st = State.Status;
        Icon ico;
        if (NeedsSetup || State.Offline || State.AuthFailed) ico = _icoOffline;
        else if (st?.StampedIn == true) ico = st.OnBreak ? _icoBreak : _icoIn;
        else ico = _icoOut;
        if (!ReferenceEquals(ico, _lastIcon)) { _tray.Icon = ico; _lastIcon = ico; }
        UpdateTooltip();
    }

    void UpdateTooltip()
    {
        string tip;
        var st = State.Status;
        if (NeedsSetup) tip = "Lupax · Bitte anmelden";
        else if (State.AuthFailed) tip = "Lupax · Anmeldung fehlgeschlagen";
        else if (State.Offline) tip = "Lupax nicht erreichbar" + (st?.StampedIn == true ? " · zuletzt eingestempelt" : "");
        else if (st == null) tip = "Lupax";
        else if (!st.StampedIn) tip = "Lupax · Nicht eingestempelt";
        else
        {
            var net = Format.DurText(st.LiveNetMs(Js.Now()));
            tip = st.OnBreak ? "Lupax · Pause · " + net
                : "Lupax · Eingestempelt seit " + (st.DateIn != null ? Format.Hm(st.DateIn.Value) : "?") + " · " + net;
        }
        if (Busy) tip = "Lupax · Bitte warten …";
        if (tip.Length > 127) tip = tip.Substring(0, 127);
        if (tip != _lastTip) { _tray.Text = tip; _lastTip = tip; }
    }

    void UpdateMenu()
    {
        bool stampedIn = State.Status?.StampedIn == true;
        _miToggle.Text = NeedsSetup ? "Anmelden …" : stampedIn ? "Gehen" : "Kommen";
        _miToggle.Enabled = !Busy;
        _miBreak.Visible = stampedIn && !NeedsSetup;
        _miBreak.Text = State.Status?.OnBreak == true ? "Pause beenden" : "Pause starten";
        _miBreak.Enabled = !Busy;
        _miStartAt.Visible = !stampedIn && !NeedsSetup;
        _miStartAt.Enabled = !Busy;
        _miShow.Text = _win.Visible ? "Fenster ausblenden" : "Fenster anzeigen";
        _miTop.Checked = AlwaysOnTop;
        _miCompact.Checked = CompactMode;
        _miAutostart.Checked = Autostart.IsEnabled;
        _miOrg.Enabled = !NeedsSetup;
        _miRefresh.Enabled = !_updating;
        _miRefresh.Text = _updating ? "Update läuft …" : "Nach Updates suchen …";
        _miAutoUpdate.Checked = Store.Settings.AutoUpdateCheck;
        var mode = ThemeMode;
        _miThemeSystem.Checked = mode == ThemeModes.System;
        _miThemeLight.Checked = mode == ThemeModes.Light;
        _miThemeDark.Checked = mode == ThemeModes.Dark;
        ThemeApply.Menu(_menu, CurrentTheme);
    }

    // ------------------------------------------------------------ Fenster

    /// <summary>Vom Mini-Fenster: Fokusverlust (ohne Auto-Hide). Für Tray-Klick-Erkennung.</summary>
    public void NotifyWindowDeactivated()
    {
        _lastDeactivatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Tray-Linksklick: Vordergrund → ausblenden; sonst anzeigen/nach vorne.
    /// Der Tray-Klick deaktiviert das Fenster oft zuerst (~300 ms).
    /// </summary>
    public void ToggleWindow()
    {
        bool visible = _win.Visible;
        bool foreground = visible && IsWindowForeground();
        double? msDeact = visible ? (DateTime.UtcNow - _lastDeactivatedAt).TotalMilliseconds : null;
        if (TrayWindowToggle.Decide(visible, foreground, msDeact) == TrayClickAction.Hide)
        {
            try { SaveWindowPosition(_win.Location, Screen.FromControl(_win).DeviceName); } catch { }
            _win.Hide();
            return;
        }
        ShowWindow();
    }

    bool IsWindowForeground()
    {
        try
        {
            if (!_win.Visible || _win.IsDisposed) return false;
            if (Form.ActiveForm == _win) return true;
            return Native.GetForegroundWindow() == _win.Handle;
        }
        catch { return false; }
    }

    public void ShowWindow()
    {
        if (_exiting) return;
        // Nach mehr als 2 Stunden oder an einem neuen Tag wieder die aktuelle Woche zeigen (wie im Widget).
        if (WeekOffset != 0 && !_win.Visible && (DateTime.Now - _windowHiddenAt > TimeSpan.FromHours(2) || _windowHiddenAt.Date != DateTime.Today))
            WeekOffset = 0;
        if (WeekOffset == 0) { Week = _svc.CachedWeek(0) ?? Week; }
        if (_win.WindowState == FormWindowState.Minimized)
            _win.WindowState = FormWindowState.Normal;
        _win.ShowNearTray();
        _ = RefreshAsync(false);
        _ = LoadWeekAsync(WeekOffset, false);
    }

    public void HideWindow() => _win.Hide();

    public void SetAlwaysOnTop(bool on)
    {
        Store.Settings.AlwaysOnTop = on;
        Store.SaveSettings();
        _win.ApplyTopMost();
    }

    /// <summary>Kompaktmodus (Wochenansicht aus) speichern und Fensterhöhe anpassen.</summary>
    public void SetCompactMode(bool on)
    {
        Store.Settings.CompactMode = on;
        Store.SaveSettings();
        _win.UpdateView();
    }

    /// <summary>Darstellung wählen (System/Hell/Dunkel), speichern und sofort anwenden.</summary>
    public void SetThemeMode(string mode)
    {
        Store.Settings.ThemeMode = ThemeModes.Normalize(mode);
        Store.SaveSettings();
        _win.ApplyTheme();
        ThemeApply.Menu(_menu, CurrentTheme);
    }

    /// <summary>Fensterposition merken (angeheftet und nicht); für Tray-Klick und Neustart.</summary>
    public void SaveWindowPosition(Point p, string? screenDeviceName = null)
    {
        Store.Settings.WindowLeft = p.X;
        Store.Settings.WindowTop = p.Y;
        if (screenDeviceName != null) Store.Settings.WindowScreen = screenDeviceName;
        Store.SaveSettings();
    }

    void ToggleAutostart()
    {
        try { Autostart.Set(!Autostart.IsEnabled); }
        catch (Exception ex) { Log.Error(ex); ShowHint("Autostart konnte nicht geändert werden:\n" + ex.Message, true, "Autostart"); }
    }

    // ------------------------------------------------------------ Dialoge

    void PromptLoginAfterAuthFailure()
    {
        if (_authPrompted || _loginOpen) return;
        _authPrompted = true;
        _tray.ShowBalloonTip(6000, "Lupax", "Anmeldung fehlgeschlagen – bitte Zugangsdaten prüfen.", ToolTipIcon.Warning);
        OpenLogin("Anmeldung fehlgeschlagen. Bitte E-Mail und Passwort prüfen.");
    }

    public void OpenLogin(string? message)
    {
        if (_loginOpen) return;
        _loginOpen = true;
        bool ok;
        try
        {
            using var dlg = new LoginDialog(_svc, _svc.Email, message, CurrentTheme);
            ok = WithWindowHeld(() => dlg.ShowDialog()) == DialogResult.OK;
        }
        finally { _loginOpen = false; }
        if (ok)
        {
            _authPrompted = false;
            State = new AppState { Status = Store.Cache.Status, Overtime = Store.Cache.Overtime };
            Week = null;
            _lastAccount = DateTime.MinValue;
            UpdateTray();
            _win.UpdateView();
            _ = RefreshAsync(true);
        }
        else if (NeedsSetup)
        {
            UpdateTray();
            _win.UpdateView();
        }
    }

    void ChooseOrganization()
    {
        if (NeedsSetup) { OpenLogin(null); return; }
        using var dlg = new OrgDialog(_svc, CurrentTheme);
        if (dlg.ShowDialog() == DialogResult.OK && dlg.SelectedId != null)
        {
            _svc.SetOrganization(dlg.SelectedId);
            Week = null;
            _lastAccount = DateTime.MinValue;
            _ = RefreshAsync(true);
        }
    }

    // ------------------------------------------------------------ Ende

    void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            Store.Settings.ShowWindowOnStart = AlwaysOnTop && _win.Visible;
            Store.SaveSettings();
        }
        catch { }
        _refreshTimer.Stop();
        _tickTimer.Stop();
        _tray.Visible = false;
        _win.AllowClose = true;
        _win.Close();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _showWait?.Unregister(null);
            _refreshTimer.Dispose();
            _tickTimer.Dispose();
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
            _win.Dispose();
            _icoIn.Dispose(); _icoBreak.Dispose(); _icoOut.Dispose(); _icoOffline.Dispose();
        }
        base.Dispose(disposing);
    }
}
