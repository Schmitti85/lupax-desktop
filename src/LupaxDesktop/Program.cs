using System.Drawing.Imaging;
using Lupax.Core;

namespace LupaxDesktop;

static class Program
{
    const string MutexName = @"Local\LupaxDesktop.SingleInstance";
    internal const string ShowEventName = @"Local\LupaxDesktop.ShowWindow";

    [STAThread]
    static void Main(string[] args)
    {
        // Preview/Screenshot: kein Mutex, kein AppData, keine API, kein Tray
        if (TryRunPreviewDialog(args))
            return;
        if (TryRunPreviewAccent(args))
            return;
        if (TryRunPreviewDayFeatures(args))
            return;

        bool updated = args.Any(a => string.Equals(a, "--updated", StringComparison.OrdinalIgnoreCase));
        using var mutex = new Mutex(true, MutexName, out bool created);
        if (!created && updated)
        {
            // Nach einem Update: warten, bis sich die alte Version beendet hat.
            try { created = mutex.WaitOne(TimeSpan.FromSeconds(30)); }
            catch (AbandonedMutexException) { created = true; }
        }
        if (!created)
        {
            // Läuft schon: das vorhandene Fenster nach vorne holen und beenden.
            try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { }
            return;
        }
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

        SelfUpdate.CleanupOld();
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error(e.Exception); e.SetObserved(); };
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());

        string? apiBase = args.FirstOrDefault(a => a.StartsWith("--api=", StringComparison.OrdinalIgnoreCase))?.Substring(6);
        bool autostart = args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase));

        var store = new AppStore(Paths.DataDir, new DpapiProtector());
        var svc = new LupaxService(store, apiBase);
        using var app = new TrayApp(store, svc, showEvent, autostart, updated);
        Application.Run(app);
        GC.KeepAlive(mutex);
    }

    /// <summary>
    /// <c>--preview-dialog [light|dark]</c> öffnet nur „Arbeit starten“ mit Fake-Daten.
    /// Optional <c>--screenshot &lt;path&gt;</c>: PNG speichern (PrintWindow, Monitor-DPI) und beenden.
    /// </summary>
    static bool TryRunPreviewDialog(string[] args)
    {
        int idx = Array.FindIndex(args, a => string.Equals(a, "--preview-dialog", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;

        string mode = "light";
        if (idx + 1 < args.Length && !args[idx + 1].StartsWith('-'))
        {
            var m = args[idx + 1].Trim().ToLowerInvariant();
            if (m is "light" or "dark") mode = m;
        }

        string? shotPath = null;
        int sIdx = Array.FindIndex(args, a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
        if (sIdx >= 0 && sIdx + 1 < args.Length && !string.IsNullOrWhiteSpace(args[sIdx + 1]))
            shotPath = args[sIdx + 1];

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        bool dark = mode == "dark";
        var theme = (dark ? Theme.DarkTheme : Theme.LightTheme).WithAccent(ColorTranslator.FromHtml("#dc2626"));
        var projects = new List<ProjectOption>
        {
            new() { Id = 1, Title = "26-1181 - DFB AO Bundestag Messe FFM" },
            new() { Id = 2, Title = "Kurzprojekt" },
            new() { Id = 3, Title = "Weiteres Projekt mit längerem Namen zum Testen" },
        };

        using var dlg = new StartWorkDialog(theme, projects, preferredProjectId: 1);
        dlg.StartPosition = FormStartPosition.CenterScreen;
        dlg.TopMost = true;
        dlg.ShowInTaskbar = true;
        dlg.Text = "Lupax Desktop – Arbeit starten (Preview)";

        if (shotPath != null)
        {
            dlg.Shown += (_, _) =>
            {
                // Fokus auf Zeitfeld (Segment-Pill), dann paint + Capture
                Application.DoEvents();
                dlg.Activate();
                Application.DoEvents();
                Thread.Sleep(250);
                Application.DoEvents();
                try
                {
                    CaptureWindowPng(dlg, shotPath);
                }
                catch (Exception ex)
                {
                    try { Console.Error.WriteLine("screenshot failed: " + ex.Message); } catch { }
                    Environment.ExitCode = 1;
                }
                dlg.Close();
            };
            Application.Run(dlg);
        }
        else
        {
            Application.Run(dlg);
        }
        return true;
    }

    /// <summary>
    /// Tagesdetail / Pause / Nachtragen / Löschen-Vorschau (Fake-Daten).
    /// <c>--preview-day|pause|nachtragen|delete [light|dark] [--screenshot path]</c>
    /// </summary>
    static bool TryRunPreviewDayFeatures(string[] args)
    {
        string? kind = null;
        int idx = -1;
        foreach (var name in new[] { "--preview-day", "--preview-pause", "--preview-nachtragen", "--preview-delete" })
        {
            idx = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) { kind = name[10..]; break; } // after "--preview-"
        }
        if (kind == null) return false;

        string mode = "light";
        if (idx + 1 < args.Length && !args[idx + 1].StartsWith('-'))
        {
            var m = args[idx + 1].Trim().ToLowerInvariant();
            if (m is "light" or "dark") mode = m;
        }
        string? shotPath = null;
        int sIdx = Array.FindIndex(args, a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
        if (sIdx >= 0 && sIdx + 1 < args.Length && !string.IsNullOrWhiteSpace(args[sIdx + 1]))
            shotPath = args[sIdx + 1];

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        bool dark = mode == "dark";
        var theme = (dark ? Theme.DarkTheme : Theme.LightTheme).WithAccent(ColorTranslator.FromHtml("#dc2626"));

        Form dlg = kind switch
        {
            "day" => new DayDetailDialog(theme, DayDetailPreviewData.SampleDay(2),
                DateTime.Today.AddDays(-1).ToString("dddd, dd.MM.yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))),
            "pause" => new PauseEditDialog(theme, DayDetailPreviewData.SampleDetail().Breaks[0],
                DateTimeOffset.Now.Date.AddHours(8), DateTimeOffset.Now.Date.AddHours(17)),
            "nachtragen" => new NachtragenDialog(theme, DayDetailPreviewData.SampleProjects(), DateTime.Today.AddDays(-1)),
            "delete" => new DeleteConfirmDialog(theme, "Eintrag löschen?",
                "Diesen Arbeitseintrag wirklich löschen? Das kann nicht rückgängig gemacht werden."),
            _ => throw new InvalidOperationException(kind),
        };
        dlg.StartPosition = FormStartPosition.CenterScreen;
        dlg.TopMost = true;
        dlg.ShowInTaskbar = true;

        if (shotPath != null)
        {
            dlg.Shown += (_, _) =>
            {
                dlg.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        dlg.Refresh();
                        dlg.Update();
                        Application.DoEvents();
                        Thread.Sleep(250);
                        Application.DoEvents();
                        // Warte auf mindestens ein Paint
                        for (int i = 0; i < 40 && dlg.Width < 10; i++) { Application.DoEvents(); Thread.Sleep(25); }
                        CaptureWindowPng(dlg, shotPath);
                    }
                    catch (Exception ex)
                    {
                        try { Console.Error.WriteLine("screenshot failed: " + ex.Message); } catch { }
                        Environment.ExitCode = 1;
                    }
                    dlg.Close();
                }));
            };
        }
        Application.Run(dlg);
        return true;
    }

    /// <summary>
    /// <c>--preview-accent [light|dark]</c>: Mini-Fenster mit Fake-Daten + offenem Akzent-Popup.
    /// Optional <c>--screenshot &lt;path&gt;</c>: PNG von Fenster+Popup (Monitor-DPI), dann Exit.
    /// </summary>
    static bool TryRunPreviewAccent(string[] args)
    {
        int idx = Array.FindIndex(args, a => string.Equals(a, "--preview-accent", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return false;

        string mode = "light";
        if (idx + 1 < args.Length && !args[idx + 1].StartsWith('-'))
        {
            var m = args[idx + 1].Trim().ToLowerInvariant();
            if (m is "light" or "dark") mode = m;
        }

        string? shotPath = null;
        int sIdx = Array.FindIndex(args, a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
        if (sIdx >= 0 && sIdx + 1 < args.Length && !string.IsNullOrWhiteSpace(args[sIdx + 1]))
            shotPath = args[sIdx + 1];

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        string previewDir = Path.Combine(Path.GetTempPath(), "lupax-desktop-preview-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(previewDir);
        try
        {
            var store = new AppStore(previewDir, new DpapiProtector());
            store.Settings.ThemeMode = mode == "dark" ? ThemeModes.Dark : ThemeModes.Light;
            store.Settings.AccentColor = "#dc2626";
            store.Settings.AlwaysOnTop = true;
            store.Settings.ShowWindowOnStart = true;
            store.Settings.AutoUpdateCheck = false;
            store.Settings.CompactMode = false;
            store.Settings.DailyTargetMinutes = 480;
            // Fake-Credentials nur damit NeedsSetup false bleibt (keine API-Calls im Preview)
            store.Settings.Email = "preview@local";
            store.Settings.PasswordProtected = store.Protect("preview");
            store.Settings.TokenProtected = store.Protect("preview");
            store.Settings.OrgId = "preview";

            var now = DateTimeOffset.Now;
            var since = now.AddHours(-3);
            store.Cache.Status = new StampStatus
            {
                StampedIn = true,
                OnBreak = false,
                DateIn = since,
                Since = since,
                NetMs = (now - since).TotalMilliseconds,
                ServerTime = now,
                Organization = "Preview Org",
            };
            store.Cache.Overtime = "+1:12";
            store.Cache.SavedAt = Js.NowMs;
            store.Cache.ApiDailyTargetMinutes = 480;
            var mon = Format.WeekMondayFor(0);
            var weekKey = Format.Ymd(mon);
            store.Cache.Weeks[weekKey] = new WeekData
            {
                Key = weekKey,
                From = Format.Ymd(mon),
                To = Format.Ymd(mon.AddDays(6)),
                WeekWorkMs = 3 * 3600_000,
                WeekHasOpen = true,
                FetchedAt = Js.NowMs,
                Rows =
                {
                    new WeekEntry { DateIn = since, DateOut = null, NetMs = (now - since).TotalMilliseconds },
                    new WeekEntry { DateIn = mon.AddDays(1).AddHours(8), DateOut = mon.AddDays(1).AddHours(16), NetMs = 7.5 * 3600_000, BreakMs = 0.5 * 3600_000 },
                },
            };

            var svc = new LupaxService(store, "http://127.0.0.1:9"); // unerreichbar – Preview ruft nicht an
            using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\LupaxDesktop.PreviewAccent." + Guid.NewGuid().ToString("N"));
            using var app = new TrayApp(store, svc, showEvent, autostart: false, updated: false, previewMode: true);

            void OpenAccentAndMaybeShot()
            {
                try
                {
                    app.PreviewWindow.UpdateView();
                    app.PreviewWindow.Refresh();
                    Application.DoEvents();
                    Thread.Sleep(100);

                    app.ShowAccentPicker();
                    var popup = WaitForAccentPopupReady(timeoutMs: 4000);
                    if (popup == null)
                    {
                        try { Console.Error.WriteLine("screenshot failed: accent popup did not open"); } catch { }
                        Environment.ExitCode = 1;
                        app.PreviewExit();
                        return;
                    }

                    // Sicherstellen: Popup sichtbar, Layout fertig, mindestens ein Paint
                    popup.Refresh();
                    popup.Update();
                    app.PreviewWindow.Refresh();
                    app.PreviewWindow.Update();
                    Application.DoEvents();
                    Thread.Sleep(200);
                    Application.DoEvents();

                    if (shotPath != null)
                    {
                        try
                        {
                            CaptureAccentPreviewPng(app, shotPath);
                        }
                        catch (Exception ex)
                        {
                            try { Console.Error.WriteLine("screenshot failed: " + ex.Message); } catch { }
                            Environment.ExitCode = 1;
                        }
                        app.PreviewExit();
                    }
                }
                catch (Exception ex) { Log.Error(ex); }
            }

            // Erst nach vollständigem Show des Mini-Fensters öffnen (nicht im Shown-Handler synchron)
            app.PreviewWindow.Shown += (_, _) =>
            {
                app.PreviewWindow.BeginInvoke(new Action(() =>
                {
                    // Nächster Idle-Tick: Fenster ist wirklich sichtbar
                    app.PreviewWindow.BeginInvoke(new Action(OpenAccentAndMaybeShot));
                }));
            };
            Application.Run(app);
        }
        finally
        {
            try { Directory.Delete(previewDir, recursive: true); } catch { }
        }
        return true;
    }

    /// <summary>Wartet bis Akzent-Popup sichtbar ist und mindestens einmal gezeichnet wurde.</summary>
    static AccentPickerPopup? WaitForAccentPopupReady(int timeoutMs)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            Application.DoEvents();
            foreach (Form f in Application.OpenForms)
            {
                if (f is AccentPickerPopup pop && pop.Visible && pop.IsHandleCreated)
                {
                    if (!pop.FirstPaintDone)
                    {
                        pop.Refresh();
                        pop.Update();
                        Application.DoEvents();
                    }
                    if (pop.FirstPaintDone && pop.Width > 0 && pop.Height > 0)
                        return pop;
                }
            }
            Thread.Sleep(30);
        }
        return null;
    }

    /// <summary>Mini-Fenster + Akzent-Popup (Union der Bounds) als PNG.</summary>
    static void CaptureAccentPreviewPng(TrayApp app, string path)
    {
        var win = app.PreviewWindow;
        Rectangle bounds = win.Bounds;
        AccentPickerPopup? pop = null;
        foreach (Form f in Application.OpenForms)
        {
            if (f is AccentPickerPopup p && p.Visible)
            {
                pop = p;
                bounds = Rectangle.Union(bounds, p.Bounds);
            }
        }
        if (pop == null)
            throw new InvalidOperationException("Accent popup not visible for screenshot");
        CaptureScreenRectPng(bounds, path);
    }

    static void CaptureScreenRectPng(Rectangle bounds, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        int w = Math.Max(1, bounds.Width);
        int h = Math.Max(1, bounds.Height);
        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            try { g.CopyFromScreen(bounds.Location, Point.Empty, new Size(w, h)); }
            catch
            {
                // Fallback: nur sichtbare Forms per PrintWindow zusammensetzen
                g.Clear(Color.Transparent);
                foreach (Form f in Application.OpenForms)
                {
                    if (!f.Visible) continue;
                    var r = f.Bounds;
                    if (!bounds.IntersectsWith(r)) continue;
                    using var part = new Bitmap(Math.Max(1, f.Width), Math.Max(1, f.Height), PixelFormat.Format32bppArgb);
                    CaptureWindowToBitmap(f, part);
                    g.DrawImage(part, r.X - bounds.X, r.Y - bounds.Y);
                }
            }
        }
        bmp.Save(path, ImageFormat.Png);
    }

    /// <summary>Fenster inkl. Non-Client bei aktueller Monitor-DPI als PNG speichern.</summary>
    static void CaptureWindowPng(Form f, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        using var bmp = new Bitmap(Math.Max(1, f.Width), Math.Max(1, f.Height), PixelFormat.Format32bppArgb);
        CaptureWindowToBitmap(f, bmp);
        bmp.Save(path, ImageFormat.Png);
    }

    static void CaptureWindowToBitmap(Form f, Bitmap bmp)
    {
        using var g = Graphics.FromImage(bmp);
        IntPtr hdc = g.GetHdc();
        try
        {
            bool ok = Native.PrintWindow(f.Handle, hdc, Native.PW_RENDERFULLCONTENT);
            if (!ok) ok = Native.PrintWindow(f.Handle, hdc, 0);
            if (!ok)
            {
                g.ReleaseHdc(hdc);
                hdc = IntPtr.Zero;
                f.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            }
        }
        finally
        {
            if (hdc != IntPtr.Zero) g.ReleaseHdc(hdc);
        }
    }
}

static class Paths
{
    public static string DataDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lupax Desktop");
}

/// <summary>Fehlerprotokoll (nur Ausnahmen, niemals Zugangsdaten).</summary>
static class Log
{
    public static void Error(Exception? e)
    {
        if (e == null) return;
        try
        {
            Directory.CreateDirectory(Paths.DataDir);
            var f = Path.Combine(Paths.DataDir, "fehler.log");
            if (File.Exists(f) && new FileInfo(f).Length > 256 * 1024) File.Delete(f);
            File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + e.GetType().Name + ": " + e.Message + Environment.NewLine + e.StackTrace + Environment.NewLine + Environment.NewLine);
        }
        catch { }
    }
}

/// <summary>Austausch der laufenden EXE nach einem Update.</summary>
static class SelfUpdate
{
    public static Version Current => System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
    public static string CurrentText => UpdateLogic.Show(Current);

    static string ExePath => Environment.ProcessPath ?? Application.ExecutablePath;
    static string OldPath(string exe) => Path.Combine(Path.GetDirectoryName(exe)!, Path.GetFileNameWithoutExtension(exe) + ".old.exe");

    /// <summary>Beim Start: übrig gebliebene *.old.exe neben der EXE löschen.</summary>
    public static void CleanupOld()
    {
        try
        {
            var exe = ExePath;
            var dir = Path.GetDirectoryName(exe);
            if (dir == null) return;
            foreach (var f in Directory.GetFiles(dir, "*.old.exe"))
            {
                if (!Path.GetFileName(f).StartsWith("LupaxDesktop", StringComparison.OrdinalIgnoreCase)) continue;
                for (int i = 0; i < 10; i++)
                {
                    try { File.Delete(f); break; }
                    catch { Thread.Sleep(300); } // alte Instanz beendet sich evtl. gerade noch
                }
            }
        }
        catch (Exception e) { Log.Error(e); }
    }

    /// <summary>Laufende EXE umbenennen (geht auch während sie läuft), neue an ihre Stelle, neu starten.</summary>
    public static void ReplaceAndRestart(string newExe)
    {
        var exe = ExePath;
        var old = OldPath(exe);
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);
        try { File.Move(newExe, exe); }
        catch
        {
            try { File.Move(old, exe); } catch { }
            throw;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--updated") { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! });
        }
        catch
        {
            // Neue Version startet nicht: alte wiederherstellen
            try { File.Move(exe, newExe, true); File.Move(old, exe); } catch { }
            throw;
        }
    }
}
