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
    readonly ToolStripMenuItem _miThemeSystem, _miThemeLight, _miThemeDark, _miTheme;
    readonly ToolStripMenuItem _miAccent, _miAccentWindows;
    readonly List<ToolStripMenuItem> _miAccentPresets = new();
    readonly ToolStripMenuItem _miTarget;
    AccentPickerPopup? _openAccentPopup;
    DateTime _accentClosedAtUtc = DateTime.MinValue;
    /// <summary>Preview-Modus: kein Tray, keine API/Login/Updates; Temp-Store.</summary>
    readonly bool _previewMode;
    readonly ToolStripMenuItem _miBreak;
    readonly ToolStripMenuItem _miToggle, _miShow, _miTop, _miCompact, _miAutostart, _miOrg, _miCreds, _miRefresh, _miAutoUpdate, _miVersion, _miExit;
    readonly RegisteredWaitHandle? _showWait;
    readonly List<ToolStripMenuItem> _miTargetPresets = new();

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
    /// <summary>Gespeicherte Akzentfarbe (#RRGGBB) oder null = Windows.</summary>
    public string? AccentColorHex => AccentColors.Normalize(Store.Settings.AccentColor);
    public Theme CurrentTheme => Theme.For(ThemeMode, AccentColorHex);
    public bool NeedsSetup => !_previewMode && !_svc.HasCredentials;
    public int DailyTargetMinutes => State.DailyTargetMinutes > 0 ? State.DailyTargetMinutes : _svc.EffectiveDailyTargetMinutes();

    /// <summary>Aktuelle Woche aus Cache (auch wenn die Anzeige eine andere KW zeigt).</summary>
    public WeekData? CurrentWeekData() => WeekOffset == 0 ? Week : _svc.CachedWeek(0);

    DateTime _lastAccount = DateTime.MinValue, _lastWeekLoad = DateTime.MinValue, _windowHiddenAt = DateTime.MinValue;
    DateTime _lastDeactivatedAt = DateTime.MinValue;
    bool _refreshAgain, _refreshAgainFull, _loginOpen, _authPrompted, _exiting;
    int _weekReq;
    string _lastTip = "";
    Icon? _ownedTrayIcon;
    string _trayIconKey = "";
    DateTime _lastTrayIconMinute = DateTime.MinValue;

    public TrayApp(AppStore store, LupaxService svc, EventWaitHandle showEvent, bool autostart, bool updated = false, bool previewMode = false)
    {
        Store = store;
        _svc = svc;
        _previewMode = previewMode;
        if (!_previewMode) Autostart.FixPathIfNeeded();

        _menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        _miToggle = new ToolStripMenuItem("Kommen", null, (_, _) => _ = ToggleAsync()) { Font = new Font(SystemFonts.MenuFont ?? Control.DefaultFont, FontStyle.Bold) };
        _miBreak = new ToolStripMenuItem("Pause starten", null, (_, _) => _ = ToggleBreakAsync());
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
        _miAccentWindows = new ToolStripMenuItem("Windows-Akzentfarbe", null, (_, _) => SetAccentColor(null)) { Tag = "radio" };
        _miAccent = new ToolStripMenuItem("Akzentfarbe");
        foreach (var (name, hex) in AccentColors.Presets)
        {
            var mi = new ToolStripMenuItem(name, null, (_, _) => SetAccentColor(hex)) { Tag = hex };
            _miAccentPresets.Add(mi);
            _miAccent.DropDownItems.Add(mi);
        }
        _miAccent.DropDownItems.Add(new ToolStripSeparator());
        _miAccent.DropDownItems.Add(_miAccentWindows);
        _miAccent.DropDownItems.Add(new ToolStripMenuItem("Eigene Farbe …", null, (_, _) => ChooseCustomAccentColor()));
        if (_miAccent.DropDown is ToolStripDropDownMenu accentDd) { accentDd.ShowImageMargin = false; accentDd.ShowCheckMargin = true; }
        _miTarget = new ToolStripMenuItem("Soll-Arbeitszeit");
        foreach (var m in DailyProgress.PresetMinutes)
        {
            double h = m / 60.0;
            string label = h == Math.Floor(h) ? ((int)h) + " h" : h.ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " h";
            var mi = new ToolStripMenuItem(label, null, (_, _) => SetDailyTargetMinutes(m)) { Tag = m };
            _miTargetPresets.Add(mi);
            _miTarget.DropDownItems.Add(mi);
        }
        _miTarget.DropDownItems.Add(new ToolStripSeparator());
        _miTarget.DropDownItems.Add(new ToolStripMenuItem("Andere …", null, (_, _) => ChooseCustomDailyTarget()));
        if (_miTarget.DropDown is ToolStripDropDownMenu targetDd) { targetDd.ShowImageMargin = false; targetDd.ShowCheckMargin = true; }
        _menu.Items.AddRange(new ToolStripItem[]
        {
            _miToggle, _miBreak, _miShow, new ToolStripSeparator(), _miTop, _miCompact, _miAutostart, _miTheme, _miAccent, _miTarget, new ToolStripSeparator(),
            _miOrg, _miCreds, new ToolStripSeparator(), _miRefresh, _miAutoUpdate, _miVersion, new ToolStripSeparator(), _miExit,
        });
        _menu.Opening += (_, _) => UpdateMenu();

        _tray = new NotifyIcon { Text = "Lupax", ContextMenuStrip = _menu, Visible = !_previewMode };
        if (!_previewMode)
        {
            _tray.Icon = TrayIcons.Make(ColorTranslator.FromHtml("#6b7280"), false);
            _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ToggleWindow(); };
            _tray.BalloonTipClicked += (_, _) => ShowWindow();
        }

        _win = new MiniWindow(this);
        _ = _win.Handle; // Fenster-Handle anlegen (für BeginInvoke aus dem Hintergrund)
        _win.VisibleChanged += (_, _) => { if (!_win.Visible) _windowHiddenAt = DateTime.Now; };
        if (_previewMode) _win.AllowClose = true;

        if (!_previewMode)
        {
            _showWait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) =>
            {
                try { if (!_exiting && _win.IsHandleCreated) _win.BeginInvoke(new Action(ShowWindow)); } catch { }
            }, null, -1, false);
        }
        else _showWait = null;

        _refreshTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _refreshTimer.Tick += (_, _) => { if (!_previewMode) _ = RefreshAsync(false); };
        if (!_previewMode) _refreshTimer.Start();

        _tickTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _tickTimer.Tick += (_, _) => OnTick();
        _tickTimer.Start();

        // Gespeicherten Stand sofort zeigen, dann laden.
        State = SnapshotState(store.Cache.Status, store.Cache.Overtime, store.Cache.SavedAt, needsSetup: !_previewMode && !_svc.HasCredentials);
        Week = _previewMode ? store.Cache.Weeks.Values.FirstOrDefault() : _svc.CachedWeek(0);
        WeekFromCache = Week != null;
        if (!_previewMode) UpdateTray(forceIcon: true);
        else LastOk = DateTime.Now;

        bool showAtStart = _previewMode || !autostart || (Store.Settings.AlwaysOnTop && Store.Settings.ShowWindowOnStart);
        _win.BeginInvoke(new Action(async () =>
        {
            try
            {
                if (showAtStart) ShowWindow();
                if (_previewMode) return;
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

    /// <summary>Preview: Mini-Fenster + geöffnetes Akzent-Popup (kein Persistieren in AppData).</summary>
    internal MiniWindow PreviewWindow => _win;
    internal bool IsPreview => _previewMode;

    /// <summary>Akzent-Popup schließen; true wenn eines offen war.</summary>
    public bool CloseAccentPicker()
    {
        if (_openAccentPopup == null || _openAccentPopup.IsDisposed) return false;
        _openAccentPopup.Dismiss();
        return true;
    }

    public bool IsAccentPickerOpen => _openAccentPopup != null && !_openAccentPopup.IsDisposed;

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
                State = SnapshotState(null, null, null, needsSetup: true);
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
            UpdateTray(forceIcon: true);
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
        // Live-Zeit: nur Uhr-Region invalidieren (nicht das ganze Fenster jede Sekunde)
        else if (_win.Visible && State.Status?.StampedIn == true)
            _win.InvalidateClock();
        UpdateTooltip();
        // Tray-Fortschrittsring höchstens einmal pro Minute neu zeichnen
        if (DateTime.Now - _lastTrayIconMinute >= TimeSpan.FromMinutes(1))
            UpdateTray();
    }

    AppState SnapshotState(StampStatus? status, string? overtime, long? savedAt, bool needsSetup = false, bool offline = false, bool authFailed = false, string? error = null)
    {
        int target = _svc.EffectiveDailyTargetMinutes();
        bool fromApi = Store.Cache.ApiDailyTargetMinutes is int a && a > 0;
        return new AppState
        {
            NeedsSetup = needsSetup,
            Status = status,
            Overtime = overtime,
            SavedAt = savedAt,
            Offline = offline,
            AuthFailed = authFailed,
            Error = error,
            DailyTargetMinutes = target,
            DailyTargetFromApi = fromApi,
            DailyTargetSource = fromApi ? Store.Cache.ApiDailyTargetField : "DailyTargetMinutes",
        };
    }

    // ------------------------------------------------------------ Kommen / Gehen

    bool _startDialogOpen;

    /// <summary>
    /// Kommen: Dialog „Arbeit starten“ (Zeit + Projekt). Gehen: ein Klick.
    /// </summary>
    public async Task ToggleAsync()
    {
        if (Busy) return;
        if (!_svc.HasCredentials) { OpenLogin(null); return; }
        if (State.Status?.StampedIn != true)
        {
            await ClockInWithDialogAsync();
            return;
        }

        Busy = true;
        BusyKind = "toggle";
        UpdateTray();
        _win.UpdateView();
        string? hint = null;
        try
        {
            var r = await _svc.Toggle();
            if (r.Status != null) State = SnapshotState(r.Status, State.Overtime, Js.NowMs);
            if (r.Ok)
            {
                SetFlash(r.Message, false);
                _tray.ShowBalloonTip(4000, "Lupax", r.Message, ToolTipIcon.Info);
                WeekOffset = 0;
                Week = _svc.CachedWeek(0) ?? Week;
                WeekFromCache = Week != null;
            }
            else if (!r.AuthFailed) hint = r.Message;
            if (r.AuthFailed) PromptLoginAfterAuthFailure();
            WeekOffset = 0;
        }
        catch (Exception ex) { Log.Error(ex); hint = "Nicht umgeschaltet: " + ex.Message; }
        finally
        {
            Busy = false;
            BusyKind = null;
            UpdateTray(forceIcon: true);
            _win.UpdateView();
        }
        var refresh = RefreshAsync(true);
        if (hint != null) ShowHint(hint);
        await refresh;
    }

    /// <summary>Dialog wie Lupax „Arbeit starten“, dann POST work-schedule.</summary>
    async Task ClockInWithDialogAsync()
    {
        if (Busy || _startDialogOpen) return;
        if (State.Status?.StampedIn == true) return;
        _startDialogOpen = true;
        DateTimeOffset? start = null;
        long? projectId = null;
        try
        {
            IReadOnlyList<ProjectOption> projects = Array.Empty<ProjectOption>();
            long? preferred = null;
            try
            {
                projects = await _svc.FetchClockInProjects(DateTimeOffset.Now);
                preferred = LupaxApi.PreferDispoProjectId(projects, DateTimeOffset.Now);
            }
            catch (Exception ex) { Log.Error(ex); }

            using var dlg = new StartWorkDialog(CurrentTheme, projects, preferred);
            if (WithWindowHeld(() => dlg.ShowDialog(_win.Visible ? _win : null)) != DialogResult.OK)
                return;
            start = dlg.SelectedStart;
            projectId = dlg.SelectedProjectId;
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
            var r = await _svc.ClockInAt(start.Value, projectId);
            if (r.Status != null) State = SnapshotState(r.Status, State.Overtime, Js.NowMs);
            if (r.Ok)
            {
                SetFlash(r.Message, false);
                _tray.ShowBalloonTip(4000, "Lupax", r.Message, ToolTipIcon.Info);
                WeekOffset = 0;
                Week = _svc.CachedWeek(0) ?? Week;
                WeekFromCache = Week != null;
            }
            else if (!r.AuthFailed) hint = r.Message;
            if (r.AuthFailed) PromptLoginAfterAuthFailure();
            WeekOffset = 0;
        }
        catch (Exception ex) { Log.Error(ex); hint = "Nicht eingestempelt: " + ex.Message; }
        finally
        {
            Busy = false;
            BusyKind = null;
            UpdateTray(forceIcon: true);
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
            if (r.Status != null) State = SnapshotState(r.Status, State.Overtime, Js.NowMs);
            if (r.Ok) { SetFlash(r.Message, false); _tray.ShowBalloonTip(4000, "Lupax", r.Message, ToolTipIcon.Info); }
            else if (!r.AuthFailed) hint = r.Message;   // Hinweise/Fehler als Popup statt abgeschnitten in der Statuszeile
            if (r.AuthFailed) PromptLoginAfterAuthFailure();
        }
        catch (Exception ex) { Log.Error(ex); hint = "Pause nicht umgeschaltet: " + ex.Message; }
        finally
        {
            Busy = false;
            BusyKind = null;
            UpdateTray(forceIcon: true);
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

    void UpdateTray(bool forceIcon = false)
    {
        var st = State.Status;
        var now = Js.Now();
        var week = CurrentWeekData();
        int target = DailyTargetMinutes;
        bool showProg = DailyProgress.ShowForToday(week, st, now);
        double worked = showProg ? DailyProgress.TodayNetMs(week, st, now) : 0;
        var snap = DailyProgress.Compute(worked, target);
        double prog = showProg ? Math.Min(1.0, snap.Ratio) : -1;
        int bucket = showProg ? (int)Math.Round(prog * 20) : -1; // 5-%-Schritte

        Color fill;
        bool hollow;
        if (NeedsSetup || State.Offline || State.AuthFailed) { fill = ColorTranslator.FromHtml("#9ca3af"); hollow = true; }
        else if (st?.StampedIn == true) { fill = st.OnBreak ? ColorTranslator.FromHtml("#f59e0b") : ColorTranslator.FromHtml("#16a34a"); hollow = false; }
        else { fill = ColorTranslator.FromHtml("#6b7280"); hollow = false; }

        var th = CurrentTheme;
        Color ring = snap.OverTarget ? th.Overtime : th.Accent;
        string key = fill.ToArgb() + "|" + hollow + "|" + bucket + "|" + ring.ToArgb() + "|" + SystemInformation.SmallIconSize.Width;
        bool minuteElapsed = DateTime.Now - _lastTrayIconMinute >= TimeSpan.FromMinutes(1);
        if (forceIcon || key != _trayIconKey || minuteElapsed)
        {
            var ico = TrayIcons.Make(fill, hollow, prog, ring, snap.OverTarget);
            var old = _ownedTrayIcon;
            _tray.Icon = ico;
            _ownedTrayIcon = ico;
            _trayIconKey = key;
            _lastTrayIconMinute = DateTime.Now;
            old?.Dispose();
        }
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
            var now = Js.Now();
            var net = Format.DurText(st.LiveNetMs(now));
            tip = st.OnBreak ? "Lupax · Pause · " + net
                : "Lupax · Eingestempelt seit " + (st.DateIn != null ? Format.Hm(st.DateIn.Value) : "?") + " · " + net;
            if (DailyProgress.ShowForToday(CurrentWeekData(), st, now))
            {
                var snap = DailyProgress.Compute(DailyProgress.TodayNetMs(CurrentWeekData(), st, now), DailyTargetMinutes);
                tip += " · " + snap.Tooltip;
            }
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
        var accent = AccentColorHex;
        _miAccentWindows.Checked = accent == null;
        foreach (var mi in _miAccentPresets)
            mi.Checked = accent != null && mi.Tag is string h && string.Equals(h, accent, StringComparison.OrdinalIgnoreCase);
        int curTarget = Store.Settings.DailyTargetMinutes;
        bool fromApi = State.DailyTargetFromApi;
        _miTarget.Enabled = !fromApi; // API-Soll hat Vorrang; Menü nur wenn Einstellung gilt
        if (fromApi)
            _miTarget.Text = "Soll-Arbeitszeit (API: " + Format.HmShort(State.DailyTargetMinutes * 60000.0) + " h)";
        else
            _miTarget.Text = "Soll-Arbeitszeit";
        foreach (var mi in _miTargetPresets)
        {
            mi.Checked = !fromApi && mi.Tag is int m && m == curTarget;
            mi.Enabled = !fromApi;
        }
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

    /// <summary>Kompaktmodus (Wochenansicht aus) speichern und Fensterhöhe anpassen (animiert, Oberkante fest).</summary>
    public void SetCompactMode(bool on)
    {
        Store.Settings.CompactMode = on;
        Store.SaveSettings();
        _win.UpdateView(animateHeight: true);
    }

    public void SetDailyTargetMinutes(int minutes)
    {
        Store.Settings.DailyTargetMinutes = DailyProgress.ClampTargetMinutes(minutes);
        Store.SaveSettings();
        State = SnapshotState(State.Status, State.Overtime, State.SavedAt, NeedsSetup, State.Offline, State.AuthFailed, State.Error);
        UpdateTray(forceIcon: true);
        _win.UpdateView();
    }

    void ChooseCustomDailyTarget()
    {
        using var dlg = new DailyTargetDialog(CurrentTheme, Store.Settings.DailyTargetMinutes);
        if (WithWindowHeld(() => dlg.ShowDialog(_win.Visible ? _win : null)) == DialogResult.OK)
            SetDailyTargetMinutes(dlg.Minutes);
    }

    /// <summary>Darstellung wählen (System/Hell/Dunkel), speichern und sofort anwenden.</summary>
    public void SetThemeMode(string mode)
    {
        Store.Settings.ThemeMode = ThemeModes.Normalize(mode);
        Store.SaveSettings();
        _win.ApplyTheme();
        ThemeApply.Menu(_menu, CurrentTheme);
    }

    /// <summary>Akzentfarbe setzen (null = Windows) und überall anwenden.</summary>
    public void SetAccentColor(string? hex)
    {
        Store.Settings.AccentColor = AccentColors.Normalize(hex);
        if (!_previewMode) Store.SaveSettings();
        _win.ApplyTheme();
        if (!_previewMode)
        {
            UpdateTray(forceIcon: true);
            ThemeApply.Menu(_menu, CurrentTheme);
        }
        // Offenes Popup neu themen: schließen und Anwender wählt erneut; Farbe ist gesetzt
        if (_openAccentPopup != null && !_openAccentPopup.IsDisposed)
            _openAccentPopup.Dismiss();
    }

    /// <summary>Popup am Kopf-Button oder Tray (modelless): Presets / Windows / ColorDialog.</summary>
    public void ShowAccentPicker()
    {
        // Toggle: schon offen → schließen; Klick der gerade per Deactivate geschlossen hat → nicht sofort neu öffnen
        if (_openAccentPopup != null && !_openAccentPopup.IsDisposed)
        {
            _openAccentPopup.Dismiss();
            return;
        }
        if ((DateTime.UtcNow - _accentClosedAtUtc).TotalMilliseconds < 280)
            return;

        Rectangle anchor;
        if (_win.Visible && !_win.IsDisposed)
        {
            // Unter dem Akzent-Button (Close, Pin, Akzent → ~74px vom rechten Rand)
            var screen = _win.PointToScreen(new Point(_win.ClientSize.Width - (int)Math.Round(86 * _win.DeviceDpi / 96f), (int)Math.Round(28 * _win.DeviceDpi / 96f)));
            anchor = new Rectangle(screen, Size.Empty);
        }
        else
        {
            anchor = new Rectangle(Cursor.Position, Size.Empty);
        }

        var popup = new AccentPickerPopup(
            CurrentTheme,
            AccentColorHex,
            SetAccentColor,
            () => Store.Settings.CustomAccentColors ?? new List<string>(),
            list =>
            {
                Store.Settings.CustomAccentColors = list;
                if (!_previewMode) Store.SaveSettings();
            });
        _openAccentPopup = popup;
        _win.HoldOpen++;
        popup.FormClosed += (_, _) =>
        {
            if (ReferenceEquals(_openAccentPopup, popup)) _openAccentPopup = null;
            _accentClosedAtUtc = DateTime.UtcNow;
            if (_win.HoldOpen > 0) _win.HoldOpen--;
            try { popup.Dispose(); } catch { }
        };
        popup.Location = new Point(anchor.X - popup.Width + (int)Math.Round(22 * popup.DeviceDpi / 96f), anchor.Y);
        var wa = Screen.FromPoint(popup.Location).WorkingArea;
        popup.Left = Math.Max(wa.Left, Math.Min(popup.Left, wa.Right - popup.Width));
        popup.Top = Math.Max(wa.Top, Math.Min(popup.Top, wa.Bottom - popup.Height));
        // Modelless: Klicks ins Mini-Fenster schließen per Deactivate; Icon-Klick togglet
        if (_win.Visible && !_win.IsDisposed) popup.Show(_win);
        else popup.Show();
    }

    void ChooseCustomAccentColor()
    {
        using var dlg = new ColorDialog
        {
            FullOpen = true,
            SolidColorOnly = true,
            Color = Theme.ResolveAccent(AccentColorHex),
            CustomColors = AccentColors.ToColorDialogCustoms(Store.Settings.CustomAccentColors),
        };
        if (WithWindowHeld(() => dlg.ShowDialog(_win.Visible ? _win : null)) != DialogResult.OK) return;
        var hex = AccentColors.ToHex(dlg.Color.R, dlg.Color.G, dlg.Color.B);
        var customs = AccentColors.FromColorDialogCustoms(dlg.CustomColors);
        if (!customs.Contains(hex, StringComparer.OrdinalIgnoreCase)) customs.Insert(0, hex);
        Store.Settings.CustomAccentColors = customs;
        Store.SaveSettings();
        SetAccentColor(hex);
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
            State = SnapshotState(Store.Cache.Status, Store.Cache.Overtime, Store.Cache.SavedAt);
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

    /// <summary>Preview beenden (kein Speichern in AppData).</summary>
    internal void PreviewExit()
    {
        if (!_previewMode) return;
        Exit();
    }

    /// <summary>Tageszeile angeklickt → Arbeitsübersicht (ein oder mehrere Einträge).</summary>
    public void ShowDayDetail(string dayKey)
    {
        if (_previewMode) return;
        if (NeedsSetup) { OpenLogin(null); return; }
        _ = ShowDayDetailAsync(dayKey);
    }

    async Task ShowDayDetailAsync(string dayKey)
    {
        try
        {
            var week = Week;
            var entriesMeta = (week?.Rows ?? new List<WeekEntry>())
                .Where(r => Format.Ymd(r.DateIn) == dayKey && !string.IsNullOrEmpty(r.Id) && !string.IsNullOrEmpty(r.OrganizationId))
                .OrderBy(r => r.DateIn)
                .ToList();
            // Laufende Buchung heute
            if (State.Status?.StampedIn == true && State.Status.DateIn != null && Format.Ymd(State.Status.DateIn.Value) == dayKey
                && !string.IsNullOrEmpty(State.Status.Id) && !string.IsNullOrEmpty(State.Status.Organization)
                && entriesMeta.All(e => e.Id != State.Status.Id))
            {
                entriesMeta.Add(new WeekEntry
                {
                    Id = State.Status.Id,
                    OrganizationId = State.Status.Organization,
                    DateIn = State.Status.DateIn.Value,
                });
            }
            if (entriesMeta.Count == 0)
            {
                // Leerer Tag → Nachtragen mit diesem Datum anbieten
                ShowNachtragen(Format.ParseYmd(dayKey));
                return;
            }

            var details = new List<WorkScheduleDetail>();
            foreach (var m in entriesMeta)
            {
                try { details.Add(await _svc.FetchWorkSchedule(m.OrganizationId!, m.Id!)); }
                catch (Exception ex)
                {
                    Log.Error(ex);
                    ShowHint("Eintrag konnte nicht geladen werden: " + LupaxApi.DescribeError(ex), true);
                    return;
                }
            }

            var dayLabel = Format.ParseYmd(dayKey).ToString("dddd, dd.MM.yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
            WithWindowHeld(() =>
            {
                using var dlg = new DayDetailDialog(
                    CurrentTheme, details, dayLabel,
                    onSave: async (d, end, comment) =>
                    {
                        try { await _svc.SaveWorkScheduleEnd(d, end, comment); return null; }
                        catch (Exception ex) { Log.Error(ex); return LupaxApi.DescribeError(ex); }
                    },
                    onDelete: async d =>
                    {
                        try { await _svc.DeleteWorkSchedule(d.OrganizationId, d.Id); return null; }
                        catch (Exception ex) { Log.Error(ex); return LupaxApi.DescribeError(ex); }
                    },
                    onEditPause: async (d, existing) =>
                    {
                        using var pd = new PauseEditDialog(CurrentTheme, existing, d.DateIn, d.DateOut ?? d.DateIn.AddHours(12));
                        if (pd.ShowDialog(_win) != DialogResult.OK || pd.Result == null) return null;
                        try
                        {
                            if (existing?.Id == null)
                                await _svc.CreateBreak(d.OrganizationId, d.Id, pd.Result.Start, pd.Result.End);
                            else
                                await _svc.UpdateBreak(d.OrganizationId, existing.Id, d.Id, pd.Result.Start, pd.Result.End!.Value);
                            return pd.Result;
                        }
                        catch (Exception ex) { Log.Error(ex); ShowHint(LupaxApi.DescribeError(ex), true); return null; }
                    },
                    onRemovePause: async (d, br) =>
                    {
                        if (string.IsNullOrEmpty(br.Id)) return null;
                        try { await _svc.DeleteBreak(d.OrganizationId, br.Id); return null; }
                        catch (Exception ex) { Log.Error(ex); return LupaxApi.DescribeError(ex); }
                    });
                dlg.ShowDialog(_win.Visible ? _win : null);
                return true;
            });
            await RefreshAsync(true);
        }
        catch (Exception ex) { Log.Error(ex); ShowHint(LupaxApi.DescribeError(ex), true); }
    }

    /// <summary>Arbeitszeit nachtragen (+ neben der Wochenliste).</summary>
    public void ShowNachtragen(DateTime? preferDay = null)
    {
        if (_previewMode) return;
        if (NeedsSetup) { OpenLogin(null); return; }
        _ = ShowNachtragenAsync(preferDay);
    }

    async Task ShowNachtragenAsync(DateTime? preferDay)
    {
        try
        {
            var dayOff = preferDay != null
                ? new DateTimeOffset(preferDay.Value.Date.AddHours(12), TimeZoneInfo.Local.GetUtcOffset(preferDay.Value.Date))
                : DateTimeOffset.Now.AddDays(-1);
            IReadOnlyList<ProjectOption> projects = Array.Empty<ProjectOption>();
            try { projects = await _svc.FetchClockInProjects(dayOff); }
            catch (Exception ex) { Log.Error(ex); }

            DateTimeOffset start = default, end = default;
            string comment = "";
            long? projectId = null;
            (DateTimeOffset Start, DateTimeOffset End)? pause = null;
            var ok = WithWindowHeld(() =>
            {
                using var dlg = new NachtragenDialog(CurrentTheme, projects, preferDay);
                if (dlg.ShowDialog(_win.Visible ? _win : null) != DialogResult.OK) return false;
                start = dlg.Start; end = dlg.End; comment = dlg.Comment; projectId = dlg.ProjectId; pause = dlg.Pause;
                return true;
            });
            if (!ok) return;

            var orgId = _svc.OrgId;
            if (string.IsNullOrEmpty(orgId))
            {
                ShowHint("Bitte zuerst eine Organisation wählen.", true);
                return;
            }
            IReadOnlyList<(DateTimeOffset Start, DateTimeOffset End)>? pauses = pause != null ? new[] { pause.Value } : null;
            try
            {
                await _svc.CreatePastWorkSchedule(orgId, start, end, comment, projectId, pauses);
                ShowHint("Arbeitszeit nachgetragen.", false);
                await RefreshAsync(true);
            }
            catch (Exception ex)
            {
                Log.Error(ex);
                ShowHint("Nachtragen fehlgeschlagen: " + LupaxApi.DescribeError(ex), true);
            }
        }
        catch (Exception ex) { Log.Error(ex); ShowHint(LupaxApi.DescribeError(ex), true); }
    }

    void Exit()
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            if (!_previewMode)
            {
                Store.Settings.ShowWindowOnStart = AlwaysOnTop && _win.Visible;
                Store.SaveSettings();
            }
        }
        catch { }
        _refreshTimer.Stop();
        _tickTimer.Stop();
        _tray.Visible = false;
        CloseAccentPicker();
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
            _ownedTrayIcon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
