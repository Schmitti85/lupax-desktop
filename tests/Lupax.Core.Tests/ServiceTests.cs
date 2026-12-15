using System.Text.Json.Nodes;

namespace Lupax.Core.Tests;

[Collection("mock")]
public class ServiceTests
{
    readonly MockServer M;
    public ServiceTests(MockServer m) { M = m; }

    static string TempDir() { var d = Path.Combine(Path.GetTempPath(), "lupax-test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

    [Fact]
    public async Task SetCredentials_StoresEncrypted_NoPlaintext()
    {
        M.Reset();
        var dir = TempDir();
        var svc = new LupaxService(new AppStore(dir, new FakeProtector()), M.Base);
        Assert.False(svc.HasCredentials);
        Assert.Equal("Anmeldung fehlgeschlagen – E-Mail oder Passwort falsch.", await svc.SetCredentials("chris@example.org", "falsch"));
        Assert.False(svc.HasCredentials);
        Assert.Null(await svc.SetCredentials(" chris@example.org ", "geheim123"));
        Assert.True(svc.HasCredentials);
        var st = await svc.LoadState(true);
        Assert.Equal("Konto +3:30 h", st.Overtime);
        var all = string.Join("\n", Directory.GetFiles(dir).Select(File.ReadAllText));
        Assert.DoesNotContain("geheim123", all);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", all); // Token ebenfalls nur verschlüsselt
        Assert.Contains("chris@example.org", all);

        // Neu laden: Zugangsdaten werden entschlüsselt
        var svc2 = new LupaxService(new AppStore(dir, new FakeProtector()), M.Base);
        Assert.True(svc2.HasCredentials);
        Assert.Equal("20", svc2.OrgId);
        Assert.False((await svc2.LoadState(false)).Offline);
    }

    [Fact]
    public async Task LoadState_Offline_UsesCache()
    {
        M.Reset(new JsonObject { ["current"] = new JsonObject { ["id"] = 1, ["date_in"] = Format.LupaxDate(DateTimeOffset.Now.AddHours(-1)), ["date_out"] = null, ["break"] = 0, ["organization"] = 20 } });
        var dir = TempDir();
        var svc = new LupaxService(new AppStore(dir, new FakeProtector()), M.Base);
        Assert.Null(await svc.SetCredentials("chris@example.org", "geheim123"));
        Assert.True((await svc.LoadState(true)).Status!.StampedIn);

        var off = new LupaxService(new AppStore(dir, new FakeProtector()), "http://127.0.0.1:1/api");
        var st = await off.LoadState(true);
        Assert.True(st.Offline);
        Assert.True(st.Status!.StampedIn);
        Assert.Equal("Konto +3:30 h", st.Overtime);
        Assert.NotNull(st.SavedAt);
    }

    [Fact]
    public async Task LoadState_AuthFailed_WhenPasswordChanged()
    {
        M.Reset();
        var dir = TempDir();
        var svc = new LupaxService(new AppStore(dir, new FakeProtector()), M.Base);
        Assert.Null(await svc.SetCredentials("chris@example.org", "geheim123"));
        M.Set(new JsonObject { ["validTokens"] = new JsonArray(), ["password"] = "neu" });
        var st = await svc.LoadState(false);
        Assert.True(st.AuthFailed);
        Assert.Equal("Anmeldung fehlgeschlagen", st.Error);
    }

    [Fact]
    public async Task Toggle_And_WeekCache_Paging()
    {
        M.Reset();
        var dir = TempDir();
        var svc = new LupaxService(new AppStore(dir, new FakeProtector()), M.Base);
        Assert.Null(await svc.SetCredentials("chris@example.org", "geheim123"));
        var t = await svc.Toggle();
        Assert.True(t.Ok, t.Message);
        Assert.StartsWith("Gekommen um ", t.Message);
        Assert.True(t.Status!.StampedIn);

        var (w0, c0) = await svc.LoadWeek(0);
        Assert.False(c0);
        Assert.True(w0!.WeekHasOpen);
        Assert.NotNull(svc.CachedWeek(-1)); // Nachbarwoche vorab geladen
        var (wOld, _) = await svc.LoadWeek(-60); // begrenzt auf -52
        Assert.Equal(Format.Ymd(Format.WeekMondayFor(-52)), wOld!.Key);
        Assert.Equal(new[] { -1 }, LupaxService.NeighborOffsets(0).ToArray());
        Assert.Equal(new[] { -51 }, LupaxService.NeighborOffsets(-52).ToArray());

        var t2 = await svc.Toggle();
        Assert.True(t2.Ok, t2.Message);
        Assert.Matches(@"^Gegangen um \d\d:\d\d – 0:0\d h$", t2.Message);

        // Offline: Woche aus dem Speicher
        var off = new LupaxService(new AppStore(dir, new FakeProtector()), "http://127.0.0.1:1/api");
        var (wc, fromCache) = await off.LoadWeek(-1);
        Assert.True(fromCache);
        Assert.NotNull(wc);
    }
}

public class SettingsTests
{
    [Fact]
    public void ThemeMode_DefaultSystem_AndPersists()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lupax-test-" + Guid.NewGuid().ToString("N"));
        var store = new AppStore(dir, new FakeProtector());
        Assert.Equal("system", store.Settings.ThemeMode);
        store.Settings.ThemeMode = "dark";
        store.SaveSettings();
        Assert.Equal("dark", new AppStore(dir, new FakeProtector()).Settings.ThemeMode);
        Assert.Contains("\"ThemeMode\": \"dark\"", File.ReadAllText(Path.Combine(dir, "settings.json")));
    }

    [Fact]
    public void CompactMode_DefaultFalse_Persists_AndMissingFieldIsFalse()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lupax-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var store = new AppStore(dir, new FakeProtector());
        Assert.False(store.Settings.CompactMode);
        store.Settings.CompactMode = true;
        store.SaveSettings();
        var reloaded = new AppStore(dir, new FakeProtector());
        Assert.True(reloaded.Settings.CompactMode);
        Assert.Contains("\"CompactMode\": true", File.ReadAllText(Path.Combine(dir, "settings.json")));

        // Alte settings.json ohne CompactMode: Standard false (rückwärtskompatibel)
        var dir2 = Path.Combine(Path.GetTempPath(), "lupax-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir2);
        File.WriteAllText(Path.Combine(dir2, "settings.json"), """{"Email":"a@b.c","ThemeMode":"light"}""");
        Assert.False(new AppStore(dir2, new FakeProtector()).Settings.CompactMode);
        Assert.Equal("light", new AppStore(dir2, new FakeProtector()).Settings.ThemeMode);
    }
}

public class FormatTests
{
    [Fact]
    public void Formats()
    {
        Assert.Equal("0:00:05", Format.Hms(5999));
        Assert.Equal("3:12:00", Format.Hms((3 * 60 + 12) * 60000));
        Assert.Equal("3:12 h", Format.DurText((3 * 60 + 12) * 60000 + 29000));
        Assert.Equal("3:13 h", Format.DurText((3 * 60 + 12) * 60000 + 30000));
        Assert.Equal("0:00 h", Format.DurText(-5));
        Assert.Equal(0, Format.ClampOffset(3));
        Assert.Equal(-52, Format.ClampOffset(-99));
        Assert.Equal("KW 50 · 07.–13. Dez", WeekLogic.RangeTitle(new DateTime(2026, 12, 7)));
        Assert.Equal("KW 53 · 28. Dez – 03. Jan", WeekLogic.RangeTitle(new DateTime(2026, 12, 28)));
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d[+-]\d\d:\d\d$", Format.LupaxDate(DateTimeOffset.Now));
    }

    [Fact]
    public void LiveNet_FreezesOnBreak()
    {
        var now = DateTimeOffset.Now;
        var s = new StampStatus { StampedIn = true, Since = now.AddMinutes(-30), NetMs = 1000 };
        Assert.InRange(s.LiveNetMs(now), 30 * 60000 - 1, 30 * 60000 + 1);
        s.OnBreak = true;
        Assert.Equal(1000, s.LiveNetMs(now));
    }
}
