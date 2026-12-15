using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Lupax.Core;

/// <summary>Eine veröffentlichte Version (GitHub Release).</summary>
public sealed class UpdateInfo
{
    public Version Version { get; init; } = new(0, 0, 0);
    public string Tag { get; init; } = "";
    public string Notes { get; init; } = "";
    public string? ExeUrl { get; init; }
    public long ExeSize { get; init; }
    public string? ShaUrl { get; init; }
    public string? HtmlUrl { get; init; }
}

public enum UpdateCheckKind { Available, UpToDate, NoRelease, Error }

public sealed class UpdateCheckResult
{
    public UpdateCheckKind Kind { get; init; }
    public UpdateInfo? Info { get; init; }
    public string Message { get; init; } = "";
}

/// <summary>Versionsvergleich und Auswertung der GitHub-Release-Antwort (ohne Netz, testbar).</summary>
public static class UpdateLogic
{
    /// <summary>
    /// GitHub-Repo (owner/name), in dem die fertigen Releases liegen. Einzige Stelle zum Ändern,
    /// z. B. auf "Schmitti85/lupax-desktop-releases", wenn der Quellcode privat wird.
    /// Das Repo muss öffentlich sein (die App fragt ohne Token).
    /// </summary>
    public const string ReleaseRepo = "Schmitti85/lupax-desktop";
    public const string LatestUrl = "https://api.github.com/repos/" + ReleaseRepo + "/releases/latest";
    public const string ExeAsset = "LupaxDesktop.exe";
    public const string ShaAsset = "LupaxDesktop.exe.sha256";
    public const long MinExeBytes = 1024 * 1024;

    /// <summary>„v1.2.3“, „1.2“, „V1.2.3-beta“ → 1.2.3 (Build fehlt = 0). Ungültig → null.</summary>
    public static Version? ParseVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var s = tag.Trim();
        if (s.StartsWith('v') || s.StartsWith('V')) s = s[1..];
        var m = Regex.Match(s, @"^(\d+)(?:\.(\d+))?(?:\.(\d+))?(?:\.(\d+))?(?:[-+].*)?$");
        if (!m.Success) return null;
        int P(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value) : 0;
        return new Version(P(1), P(2), P(3));
    }

    /// <summary>Normalisiert auf drei Stellen (1.1.0.0 → 1.1.0).</summary>
    public static Version Norm(Version v) => new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    public static string Show(Version v) => Norm(v).ToString(3);

    public static bool IsNewer(Version remote, Version current) => Norm(remote).CompareTo(Norm(current)) > 0;

    /// <summary>Wertet /releases/latest aus. Entwürfe und Vorabversionen werden ignoriert.</summary>
    public static UpdateInfo? ParseRelease(string json)
    {
        JsonObject? o;
        try { o = JsonNode.Parse(json) as JsonObject; } catch { return null; }
        if (o == null) return null;
        if (o["draft"]?.GetValue<bool>() == true || o["prerelease"]?.GetValue<bool>() == true) return null;
        var tag = o["tag_name"]?.GetValue<string>();
        var ver = ParseVersion(tag);
        if (ver == null) return null;
        string? exe = null, sha = null;
        long size = 0;
        if (o["assets"] is JsonArray assets)
            foreach (var a in assets.OfType<JsonObject>())
            {
                var name = a["name"]?.GetValue<string>();
                var url = a["browser_download_url"]?.GetValue<string>();
                if (url == null || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, ExeAsset, StringComparison.OrdinalIgnoreCase)) { exe = url; size = a["size"]?.GetValue<long>() ?? 0; }
                else if (string.Equals(name, ShaAsset, StringComparison.OrdinalIgnoreCase)) sha = url;
            }
        return new UpdateInfo
        {
            Version = ver, Tag = tag!, Notes = (o["body"]?.GetValue<string>() ?? "").Trim(),
            ExeUrl = exe, ExeSize = size, ShaUrl = sha, HtmlUrl = o["html_url"]?.GetValue<string>(),
        };
    }

    /// <summary>
    /// Release-Body als kurzer Klartext für das Update-Popup.
    /// Markdown (Überschriften, **fett**, Links) entfernen, Aufzählungen als „• “,
    /// nackte URLs und „Full Changelog:“-Zeilen weglassen. Max. <paramref name="maxLines"/> Zeilen
    /// und <paramref name="maxChars"/> Zeichen; bei Kürzung „ …“. Leer → null (kein Notizen-Block).
    /// </summary>
    public static string? ShortNotes(string notes, int maxChars = 400, int maxLines = 8)
    {
        if (string.IsNullOrWhiteSpace(notes)) return null;
        var rawLines = notes.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var outLines = new List<string>();
        bool more = false;
        foreach (var raw in rawLines)
        {
            var t = raw.Trim();
            if (t.Length == 0) continue;
            t = Regex.Replace(t, @"^#{1,6}\s+", "");
            bool bullet = Regex.IsMatch(t, @"^[-*+]\s+");
            if (bullet) t = Regex.Replace(t, @"^[-*+]\s+", "");
            t = Regex.Replace(t, @"\[([^\]]+)\]\([^)]*\)", "$1");
            t = Regex.Replace(t, @"\*\*([^*]+)\*\*", "$1");
            t = Regex.Replace(t, @"__([^_]+)__", "$1");
            t = Regex.Replace(t, @"(?<!\*)\*([^*]+)\*(?!\*)", "$1");
            t = Regex.Replace(t, @"https?://\S+", "");
            t = Regex.Replace(t, @"\s{2,}", " ").Trim().TrimEnd(':', ' ');
            if (t.Length == 0) continue;
            if (Regex.IsMatch(t, @"^Full\s+Changelog\b", RegexOptions.IgnoreCase)) continue;
            if (outLines.Count >= maxLines) { more = true; break; }
            outLines.Add(bullet ? "• " + t : t);
        }
        if (outLines.Count == 0) return null;
        var text = string.Join("\n", outLines);
        if (text.Length > maxChars)
        {
            text = text[..maxChars].TrimEnd() + " …";
            more = false; // bereits mit „ …“ gekürzt
        }
        else if (more) text += " …";
        return text;
    }

    /// <summary>Erster 64-stelliger Hexwert aus einer .sha256-Datei („hash  datei“ oder nur hash).</summary>
    public static string? ParseSha256(string text)
    {
        var m = Regex.Match(text ?? "", @"\b([0-9a-fA-F]{64})\b");
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    public static string FileSha256(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
    }

    /// <summary>Prüft die heruntergeladene Datei. Rückgabe: Fehlertext oder null.</summary>
    public static string? Verify(string path, long expectedSize, string? expectedSha)
    {
        var len = new FileInfo(path).Length;
        if (len <= MinExeBytes) return "Die heruntergeladene Datei ist zu klein (" + len + " Bytes).";
        if (expectedSize > 0 && len != expectedSize) return "Die heruntergeladene Datei ist unvollständig.";
        if (expectedSha != null && FileSha256(path) != expectedSha) return "Die Prüfsumme der heruntergeladenen Datei stimmt nicht.";
        return null;
    }
}

/// <summary>Fragt GitHub nach der neuesten Version und lädt sie herunter (ohne Token).</summary>
public sealed class UpdateClient : IDisposable
{
    readonly HttpClient _http;
    readonly string _latestUrl;

    public UpdateClient(Version current, string? latestUrl = null, HttpMessageHandler? handler = null)
    {
        _http = handler != null ? new HttpClient(handler) : new HttpClient();
        _http.Timeout = TimeSpan.FromMinutes(5);
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("LupaxDesktop", UpdateLogic.Show(current)));
        _latestUrl = latestUrl ?? UpdateLogic.LatestUrl;
    }

    public async Task<UpdateCheckResult> CheckAsync(Version current, CancellationToken ct = default)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, _latestUrl);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var res = await _http.SendAsync(req, cts.Token);
            if (res.StatusCode == HttpStatusCode.NotFound)
                return new UpdateCheckResult { Kind = UpdateCheckKind.NoRelease, Message = "Es ist noch keine Version zum Herunterladen veröffentlicht." };
            if (res.StatusCode == HttpStatusCode.Forbidden || (int)res.StatusCode == 429)
                return new UpdateCheckResult { Kind = UpdateCheckKind.Error, Message = "GitHub lässt gerade keine weiteren Anfragen zu. Bitte später noch einmal versuchen." };
            if (!res.IsSuccessStatusCode)
                return new UpdateCheckResult { Kind = UpdateCheckKind.Error, Message = "Die Update-Prüfung ist fehlgeschlagen (HTTP " + (int)res.StatusCode + ")." };
            var info = UpdateLogic.ParseRelease(await res.Content.ReadAsStringAsync(cts.Token));
            if (info == null)
                return new UpdateCheckResult { Kind = UpdateCheckKind.NoRelease, Message = "Es ist noch keine gültige Version veröffentlicht." };
            if (!UpdateLogic.IsNewer(info.Version, current))
                return new UpdateCheckResult { Kind = UpdateCheckKind.UpToDate, Info = info, Message = "Du hast die neueste Version (" + UpdateLogic.Show(current) + ")." };
            if (info.ExeUrl == null)
                return new UpdateCheckResult { Kind = UpdateCheckKind.Error, Info = info, Message = "Version " + UpdateLogic.Show(info.Version) + " ist veröffentlicht, enthält aber keine " + UpdateLogic.ExeAsset + "." };
            return new UpdateCheckResult { Kind = UpdateCheckKind.Available, Info = info, Message = "Version " + UpdateLogic.Show(info.Version) + " verfügbar (du hast " + UpdateLogic.Show(current) + ")." };
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return new UpdateCheckResult { Kind = UpdateCheckKind.Error, Message = "GitHub ist gerade nicht erreichbar. Bitte Internetverbindung prüfen und später erneut versuchen." };
        }
    }

    /// <summary>Lädt die EXE nach %TEMP% und prüft Größe und (falls vorhanden) SHA-256. Rückgabe: Pfad.</summary>
    public async Task<string> DownloadAsync(UpdateInfo info, string targetDir, CancellationToken ct = default)
    {
        if (info.ExeUrl == null) throw new InvalidOperationException("Keine EXE im Release.");
        string? sha = null;
        if (info.ShaUrl != null)
        {
            sha = UpdateLogic.ParseSha256(await _http.GetStringAsync(info.ShaUrl, ct));
            if (sha == null) throw new InvalidDataException("Die Prüfsummen-Datei des Releases ist ungültig.");
        }
        Directory.CreateDirectory(targetDir);
        var path = Path.Combine(targetDir, "LupaxDesktop-" + UpdateLogic.Show(info.Version) + ".exe");
        if (File.Exists(path)) File.Delete(path);
        using (var res = await _http.GetAsync(info.ExeUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            res.EnsureSuccessStatusCode();
            await using var src = await res.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(path);
            await src.CopyToAsync(dst, ct);
        }
        var err = UpdateLogic.Verify(path, info.ExeSize, sha);
        if (err != null) { try { File.Delete(path); } catch { } throw new InvalidDataException(err); }
        return path;
    }

    public void Dispose() => _http.Dispose();
}
