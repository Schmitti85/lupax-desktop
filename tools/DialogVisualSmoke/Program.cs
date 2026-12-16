using System.Drawing.Imaging;
using Lupax.Core;
using LupaxDesktop;

// Screenshots des Dialogs „Arbeit starten“ (Hell/Dunkel) – DrawToBitmap, kein Acrylic.
static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        string outDir = args.Select(a => a.StartsWith("--out=") ? a[6..] : null).FirstOrDefault(x => x != null)
            ?? Path.Combine(Path.GetTempPath(), "lupax-dialog-smoke");
        Directory.CreateDirectory(outDir);

        ApplicationConfiguration.Initialize();

        var projects = new List<ProjectOption>
        {
            new() { Id = 1, Title = "26-1181 - DFB AO Bundestag Messe FF" },
            new() { Id = 2, Title = "Kurzprojekt" },
            new() { Id = 3, Title = "Weiteres Projekt mit längerem Namen zum Testen" },
        };

        foreach (var (name, dark, accent) in new[]
        {
            ("light", false, "#dc2626"),
            ("dark", true, "#dc2626"),
        })
        {
            var theme = (dark ? Theme.DarkTheme : Theme.LightTheme).WithAccent(ColorTranslator.FromHtml(accent));
            using var dlg = new StartWorkDialog(theme, projects, preferredProjectId: 1);
            dlg.StartPosition = FormStartPosition.Manual;
            dlg.Location = new Point(80, 80);
            dlg.ShowInTaskbar = false;
            dlg.TopMost = true;
            dlg.Show();
            dlg.Refresh();
            Application.DoEvents();
            Thread.Sleep(200);
            // Fokus auf Zeitfeld → Segment-Highlight sichtbar
            dlg.Activate();
            Application.DoEvents();
            Thread.Sleep(100);

            string path = Path.Combine(outDir, $"arbeit-starten-{name}.png");
            Capture(dlg, path);
            dlg.Close();
        }

        File.WriteAllText(Path.Combine(outDir, "README.txt"),
            "Arbeit-starten dialog smoke (light/dark, red accent).\n" +
            "Check: rounded time field without square corner artefacts,\n" +
            "centred segment pill, chips aligned on one baseline,\n" +
            "Uhr vertically centred, equal button heights.\n");
        Environment.Exit(0);
    }

    static void Capture(Form f, string path)
    {
        // Client + non-client via DrawToBitmap of the form bounds
        using var bmp = new Bitmap(f.Width, f.Height, PixelFormat.Format32bppArgb);
        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
        bmp.Save(path, ImageFormat.Png);

        // Zusätzlich Bildschirmkopie (Titelzeile/DWM)
        try
        {
            var r = f.Bounds;
            using var screen = new Bitmap(r.Width, r.Height, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(screen);
            g.CopyFromScreen(r.Location, Point.Empty, r.Size);
            var screenPath = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path) + "-screen.png");
            screen.Save(screenPath, ImageFormat.Png);
        }
        catch { }
    }
}
