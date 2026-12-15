using Lupax.Core;

namespace LupaxDesktop;

static class Program
{
    const string MutexName = @"Local\LupaxDesktop.SingleInstance";
    internal const string ShowEventName = @"Local\LupaxDesktop.ShowWindow";

    [STAThread]
    static void Main(string[] args)
    {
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
