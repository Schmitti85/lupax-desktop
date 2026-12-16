using System.Diagnostics;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Lupax.Core.Tests;

/// <summary>Startet den Lupax-Mock (reference/mock-lupax-server.mjs) einmal für alle Tests.</summary>
public sealed class MockServer : IDisposable
{
    public int Port { get; }
    public string Base => "http://127.0.0.1:" + Port + "/api";
    public string RefDir { get; }
    readonly Process _proc;
    readonly HttpClient _http = new();

    public MockServer()
    {
        RefDir = Path.Combine(AppContext.BaseDirectory, "reference");
        var l = new TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); Port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var psi = new ProcessStartInfo("node", "mock-lupax-server.mjs")
        {
            WorkingDirectory = RefDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.Environment["PORT"] = Port.ToString();
        psi.Environment["TZ"] = "Europe/Berlin";
        _proc = Process.Start(psi)!;
        var line = _proc.StandardOutput.ReadLine();
        if (line == null || !line.Contains("mock lupax on")) throw new Exception("Mock startet nicht: " + _proc.StandardError.ReadToEnd());
    }

    public static readonly JsonObject Defaults = JsonNode.Parse("""
    { "email":"chris@example.org","password":"geheim123","validTokens":[],"orgs":[{"id":20,"title":"Testfirma","company":5}],
      "account":{"work_schedule_logging_orgas":[{"id":20}],"summary":{"overtime":[{"organization_id":20,"company":{"id":5},"value":3.5}]}},
      "current":null,"currentMode":"null","failLogin":false,"loginResponse":null,"currentStatus":0,
      "monthEntries":null,"monthRaw":null,"monthStatus":0,"monthExtraOrgas":null,
      "projectGroups":[{"type":"dispos","projects":[{"id":501,"title":"Dispo-Alpha"},{"id":502,"title":"Dispo-Beta"}]},{"type":"other","title":"Weitere","projects":[{"id":601,"title":"Nebenprojekt"}]}],
      "log":[] }
    """)!.AsObject();

    public void Reset(JsonObject? patch = null)
    {
        var o = Defaults.DeepClone().AsObject();
        if (patch != null) foreach (var kv in patch) o[kv.Key] = kv.Value?.DeepClone();
        Post("/__test/set", o);
    }

    public void Set(JsonObject patch) => Post("/__test/set", patch);

    void Post(string p, JsonNode body)
    {
        var r = _http.PostAsync("http://127.0.0.1:" + Port + p, new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")).Result;
        r.EnsureSuccessStatusCode();
    }

    public JsonObject State() => JsonNode.Parse(_http.GetStringAsync("http://127.0.0.1:" + Port + "/__test/state").Result)!.AsObject();
    public JsonArray Log() => State()["log"]!.AsArray();
    public void ClearLog() => Post("/__test/clearLog", new JsonObject());

    public void Dispose()
    {
        try { _proc.Kill(true); } catch { }
        _proc.Dispose();
    }
}

[CollectionDefinition("mock")]
public class MockCollection : ICollectionFixture<MockServer> { }

/// <summary>Ruft Funktionen des Original-Widgets (JS) über reference/run-widget.mjs auf.</summary>
public static class WidgetRef
{
    public static JsonNode? Run(string refDir, JsonObject cmd)
    {
        var f = Path.Combine(Path.GetTempPath(), "lupax-cmd-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(f, cmd.ToJsonString());
        try
        {
            var psi = new ProcessStartInfo("node", "run-widget.mjs \"" + f + "\"")
            {
                WorkingDirectory = refDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            psi.Environment["TZ"] = "Europe/Berlin";
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            var i = stdout.IndexOf("@@RESULT@@", StringComparison.Ordinal);
            if (p.ExitCode != 0 || i < 0) throw new Exception("Widget-Referenz fehlgeschlagen: " + stderr + stdout);
            return JsonNode.Parse(stdout.Substring(i + "@@RESULT@@".Length));
        }
        finally { File.Delete(f); }
    }
}
