using System.Net;
using System.Security.Cryptography;

namespace Lupax.Core.Tests;

public class UpdateTests
{
    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("V2.0", "2.0.0")]
    [InlineData("v1", "1.0.0")]
    [InlineData("v1.10.0-beta.1", "1.10.0")]
    [InlineData(" v1.1.0 ", "1.1.0")]
    public void ParseVersion_Valid(string tag, string expected) => Assert.Equal(expected, UpdateLogic.ParseVersion(tag)!.ToString(3));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("latest")]
    [InlineData("v")]
    [InlineData("release-1.2")]
    public void ParseVersion_Invalid(string? tag) => Assert.Null(UpdateLogic.ParseVersion(tag));

    [Theory]
    [InlineData("1.1.1", "1.1.0", true)]
    [InlineData("1.2.0", "1.1.9", true)]
    [InlineData("1.10.0", "1.9.0", true)]   // numerisch, nicht alphabetisch
    [InlineData("2.0.0", "1.99.99", true)]
    [InlineData("1.1.0", "1.1.0", false)]
    [InlineData("1.0.9", "1.1.0", false)]
    public void IsNewer(string remote, string current, bool newer)
        => Assert.Equal(newer, UpdateLogic.IsNewer(UpdateLogic.ParseVersion(remote)!, UpdateLogic.ParseVersion(current)!));

    [Fact]
    public void IsNewer_AssemblyVersionWithRevision()
        => Assert.False(UpdateLogic.IsNewer(UpdateLogic.ParseVersion("v1.1.0")!, new Version(1, 1, 0, 0)));

    const string ReleaseJson = """
    {"tag_name":"v1.2.0","name":"Lupax Desktop 1.2.0","draft":false,"prerelease":false,
     "html_url":"https://github.com/Schmitti85/lupax-desktop/releases/tag/v1.2.0","body":"- Neuer Pause-Button\r\n- Fehler behoben",
     "assets":[
      {"name":"LupaxDesktop.exe.sha256","size":90,"browser_download_url":"https://github.com/Schmitti85/lupax-desktop/releases/download/v1.2.0/LupaxDesktop.exe.sha256"},
      {"name":"LupaxDesktop.exe","size":66429568,"browser_download_url":"https://github.com/Schmitti85/lupax-desktop/releases/download/v1.2.0/LupaxDesktop.exe"},
      {"name":"Quellcode.zip","size":1000,"browser_download_url":"https://example.org/x.zip"}]}
    """;

    [Fact]
    public void ParseRelease_Full()
    {
        var r = UpdateLogic.ParseRelease(ReleaseJson)!;
        Assert.Equal("1.2.0", r.Version.ToString(3));
        Assert.Equal("v1.2.0", r.Tag);
        Assert.EndsWith("/v1.2.0/LupaxDesktop.exe", r.ExeUrl);
        Assert.Equal(66429568, r.ExeSize);
        Assert.EndsWith("/LupaxDesktop.exe.sha256", r.ShaUrl);
        Assert.Equal("- Neuer Pause-Button\r\n- Fehler behoben", r.Notes);
        Assert.Equal("- Neuer Pause-Button\n- Fehler behoben", UpdateLogic.ShortNotes(r.Notes));
    }

    [Fact]
    public void ParseRelease_EdgeCases()
    {
        Assert.Null(UpdateLogic.ParseRelease("not json"));
        Assert.Null(UpdateLogic.ParseRelease("""{"message":"Not Found"}"""));
        Assert.Null(UpdateLogic.ParseRelease("""{"tag_name":"v2.0.0","draft":true,"assets":[]}"""));
        Assert.Null(UpdateLogic.ParseRelease("""{"tag_name":"v2.0.0","prerelease":true,"assets":[]}"""));
        var noAssets = UpdateLogic.ParseRelease("""{"tag_name":"v2.0.0","body":null}""")!;
        Assert.Null(noAssets.ExeUrl);
        Assert.Null(noAssets.ShaUrl);
        Assert.Equal("", noAssets.Notes);
        Assert.Null(UpdateLogic.ShortNotes(noAssets.Notes));
        // nur https-Downloads
        Assert.Null(UpdateLogic.ParseRelease("""{"tag_name":"v2.0.0","assets":[{"name":"LupaxDesktop.exe","size":5,"browser_download_url":"http://evil/x.exe"}]}""")!.ExeUrl);
        Assert.EndsWith(" …", UpdateLogic.ShortNotes(new string('a', 900)));
    }

    [Fact]
    public void ParseSha256_Formats()
    {
        var h = new string('a', 32) + new string('B', 32);
        Assert.Equal(h.ToLowerInvariant(), UpdateLogic.ParseSha256(h + "  LupaxDesktop.exe\n"));
        Assert.Equal(h.ToLowerInvariant(), UpdateLogic.ParseSha256("SHA256 (LupaxDesktop.exe) = " + h));
        Assert.Null(UpdateLogic.ParseSha256("abc"));
    }

    [Fact]
    public void Verify_SizeAndHash()
    {
        var dir = Directory.CreateTempSubdirectory("lupaxupd").FullName;
        try
        {
            var small = Path.Combine(dir, "s.exe");
            File.WriteAllBytes(small, new byte[1000]);
            Assert.Contains("zu klein", UpdateLogic.Verify(small, 0, null));
            var big = Path.Combine(dir, "b.exe");
            var data = new byte[1_500_000]; new Random(1).NextBytes(data);
            File.WriteAllBytes(big, data);
            var sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            Assert.Null(UpdateLogic.Verify(big, data.Length, sha));
            Assert.Null(UpdateLogic.Verify(big, 0, null));
            Assert.Contains("Prüfsumme", UpdateLogic.Verify(big, data.Length, new string('0', 64)));
            Assert.Contains("unvollständig", UpdateLogic.Verify(big, data.Length + 1, sha));
        }
        finally { Directory.Delete(dir, true); }
    }

    sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        { Requests.Add(request); return Task.FromResult(f(request)); }
    }

    static HttpResponseMessage Json(string s, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(s) };

    [Fact]
    public async Task Check_Results()
    {
        var cur = new Version(1, 1, 0, 0);
        var h = new FakeHandler(_ => Json(ReleaseJson));
        using (var c = new UpdateClient(cur, null, h))
        {
            var r = await c.CheckAsync(cur);
            Assert.Equal(UpdateCheckKind.Available, r.Kind);
            Assert.Equal("Version 1.2.0 verfügbar (du hast 1.1.0).", r.Message);
            var req = h.Requests.Single();
            Assert.Equal("https://api.github.com/repos/Schmitti85/lupax-desktop/releases/latest", req.RequestUri!.ToString());
            Assert.Contains("LupaxDesktop/1.1.0", req.Headers.UserAgent.ToString());
            Assert.Null(req.Headers.Authorization);
        }
        using (var c = new UpdateClient(new Version(1, 2, 0), null, new FakeHandler(_ => Json(ReleaseJson))))
        {
            var r = await c.CheckAsync(new Version(1, 2, 0));
            Assert.Equal(UpdateCheckKind.UpToDate, r.Kind);
            Assert.Equal("Du hast die neueste Version (1.2.0).", r.Message);
        }
        using (var c = new UpdateClient(cur, null, new FakeHandler(_ => Json("""{"message":"Not Found"}""", HttpStatusCode.NotFound))))
            Assert.Equal(UpdateCheckKind.NoRelease, (await c.CheckAsync(cur)).Kind);
        using (var c = new UpdateClient(cur, null, new FakeHandler(_ => Json("{}", HttpStatusCode.Forbidden))))
            Assert.Equal(UpdateCheckKind.Error, (await c.CheckAsync(cur)).Kind);
        using (var c = new UpdateClient(cur, null, new FakeHandler(_ => throw new HttpRequestException("offline"))))
        {
            var r = await c.CheckAsync(cur);
            Assert.Equal(UpdateCheckKind.Error, r.Kind);
            Assert.Contains("nicht erreichbar", r.Message);
        }
        using (var c = new UpdateClient(cur, null, new FakeHandler(_ => Json("""{"tag_name":"v9.0.0","assets":[]}"""))))
        {
            var r = await c.CheckAsync(cur);
            Assert.Equal(UpdateCheckKind.Error, r.Kind);
            Assert.Contains("keine LupaxDesktop.exe", r.Message);
        }
    }

    [Fact]
    public async Task Download_VerifiesSha()
    {
        var data = new byte[1_200_000]; new Random(2).NextBytes(data);
        var sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        var info = UpdateLogic.ParseRelease(ReleaseJson)!;
        info = new UpdateInfo { Version = info.Version, Tag = info.Tag, ExeUrl = info.ExeUrl, ShaUrl = info.ShaUrl, ExeSize = data.Length };
        var dir = Directory.CreateTempSubdirectory("lupaxdl").FullName;
        try
        {
            string shaText = sha + "  LupaxDesktop.exe\n";
            var h = new FakeHandler(r => r.RequestUri!.AbsolutePath.EndsWith(".sha256")
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(shaText) }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) });
            using var c = new UpdateClient(new Version(1, 1, 0), null, h);
            var path = await c.DownloadAsync(info, dir);
            Assert.Equal(data, File.ReadAllBytes(path));
            shaText = new string('1', 64);
            await Assert.ThrowsAsync<InvalidDataException>(() => c.DownloadAsync(info, dir));
            Assert.False(File.Exists(path));
        }
        finally { Directory.Delete(dir, true); }
    }
}
