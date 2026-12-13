using System.Net;
using System.Text.Json;

namespace NeuroFix.Cloud.Tests;

public class CloudTests
{
    private static HttpResponseMessage InstallOk() =>
        FakeHandler.Json($$"""{"installId":"{{Samples.InstallId}}","token":"tok_0123456789abcdef0123"}""");

    [Fact]
    public async Task No_telemetry_when_consent_off()
    {
        using var dir = new TempDir();
        using var handler = new FakeHandler(_ => InstallOk());
        var client = Samples.Client(handler, dir.Path, new MemoryConsent { TelemetryEnabled = false });

        var sent = await client.SendTelemetryAsync([Samples.Event()!], CancellationToken.None);

        Assert.False(sent);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Telemetry_sends_only_allowed_fields_when_consent_on()
    {
        using var dir = new TempDir();
        using var handler = new FakeHandler(r =>
            r.RequestUri!.AbsolutePath == "/v1/install" ? InstallOk() : new HttpResponseMessage(HttpStatusCode.NoContent));
        var client = Samples.Client(handler, dir.Path);

        var sent = await client.SendTelemetryAsync([Samples.Event()!], CancellationToken.None);

        Assert.True(sent);
        using var doc = JsonDocument.Parse(handler.Bodies.Last());
        var ev = doc.RootElement.GetProperty("events")[0];
        string[] allowed =
        [
            "installId", "appVersion", "packVersion", "windowsBuild", "arch", "hardwareClass", "problemSignature",
            "recipeId", "brickIds", "recipeVersion", "metricKey", "before", "after", "outcome", "at",
        ];
        Assert.All(ev.EnumerateObject(), p => Assert.Contains(p.Name, allowed));
        Assert.Equal("2026-12-13", ev.GetProperty("at").GetString());
        Assert.Equal("improved", ev.GetProperty("outcome").GetString());
    }

    [Theory]
    [InlineData(@"C:\Users\someone\file.txt")]
    [InlineData("/home/someone/x")]
    [InlineData("rule.high_ram; DROP")]
    [InlineData("Rule.HighRam")]
    [InlineData("")]
    public void Sanitizer_rejects_paths_and_names(string bad)
    {
        Assert.Null(Samples.Event(signature: bad));
        Assert.Null(Samples.Event(metric: bad));
        Assert.Null(Samples.Event(bricks: [bad]));
    }

    [Fact]
    public void Sanitizer_rejects_local_user_and_machine_names()
    {
        foreach (var name in new[] { Environment.UserName, Environment.MachineName })
        {
            if (name.Length >= 3 && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c)))
            {
                Assert.Null(Samples.Event(signature: name));
            }

            if (name.Length >= 3)
            {
                Assert.Null(Samples.Event(signature: "rule." + name.ToLowerInvariant()));
            }
        }
    }

    [Fact]
    public void Sanitizer_rejects_bad_scalars_and_accepts_good()
    {
        Assert.NotNull(Samples.Event());
        Assert.Null(TelemetrySanitizer.Build("short", "0.1.0", 1, 26100, "x64", HardwareClass.Unknown, "a", null, ["b"], null, "m", 1, 2, TelemetryOutcome.Failed, DateTimeOffset.UtcNow));
        Assert.Null(TelemetrySanitizer.Build(Samples.InstallId, "0.1.0-beta", 1, 26100, "x64", HardwareClass.Unknown, "a", null, ["b"], null, "m", 1, 2, TelemetryOutcome.Failed, DateTimeOffset.UtcNow));
        Assert.Null(TelemetrySanitizer.Build(Samples.InstallId, "0.1.0", 1, 26100, "DESKTOP-PC", HardwareClass.Unknown, "a", null, ["b"], null, "m", 1, 2, TelemetryOutcome.Failed, DateTimeOffset.UtcNow));
        Assert.Null(TelemetrySanitizer.Build(Samples.InstallId, "0.1.0", 1, 26100, "x64", HardwareClass.Unknown, "a", null, ["b"], null, "m", double.NaN, 2, TelemetryOutcome.Failed, DateTimeOffset.UtcNow));
        Assert.Null(TelemetrySanitizer.Build(Samples.InstallId, "0.1.0", 1, 26100, "x64", HardwareClass.Unknown, "a", "r", ["b"], null, "m", 1, 2, TelemetryOutcome.Failed, DateTimeOffset.UtcNow));
        Assert.Null(TelemetrySanitizer.Build(Samples.InstallId, "0.1.0", 1, 26100, "x64", HardwareClass.Unknown, "a", null, [], null, "m", 1, 2, TelemetryOutcome.Failed, DateTimeOffset.UtcNow));
        Assert.Null(TelemetrySanitizer.Build(Samples.InstallId, "0.1.0", 1, 26100, "x64", (HardwareClass)9, "a", null, ["b"], null, "m", 1, 2, TelemetryOutcome.Failed, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task Network_failure_returns_null_not_throw()
    {
        using var dir = new TempDir();
        using var handler = new FakeHandler(_ => throw new HttpRequestException("down"));
        var client = Samples.Client(handler, dir.Path);

        Assert.Null(await client.EnsureInstallTokenAsync(CancellationToken.None));
        Assert.Null(await client.GetFlagsAsync(CancellationToken.None));
        Assert.Null(await client.DownloadLatestPackAsync(0, CancellationToken.None));
        Assert.False(await client.SendTelemetryAsync([Samples.Event()!], CancellationToken.None));
    }

    [Theory]
    [InlineData("http://api.example.test/")]
    [InlineData("ftp://api.example.test/")]
    [InlineData("file:///C:/x/")]
    public void Non_https_base_url_is_rejected(string url)
    {
        using var dir = new TempDir();
        using var handler = new FakeHandler(_ => FakeHandler.Json("{}"));
        using var http = new HttpClient(handler);
        Assert.False(CloudClient.IsHttpsBaseUrl(new Uri(url)));
        Assert.Throws<ArgumentException>(() =>
            new CloudClient(http, new CloudOptions(new Uri(url), TimeSpan.FromSeconds(5)), dir.Path, new MemoryConsent()));
        Assert.False(CloudClient.IsHttpsBaseUrl(new Uri("/relative", UriKind.Relative)));
        Assert.True(CloudClient.IsHttpsBaseUrl(new Uri("https://api.example.test/")));
    }

    [Fact]
    public async Task Redirect_is_not_followed_and_returns_null()
    {
        using var dir = new TempDir();
        using var handler = new FakeHandler(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("http://evil.example/v1/flags");
            return r;
        });
        var client = Samples.Client(handler, dir.Path);

        Assert.Null(await client.GetFlagsAsync(CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Malformed_json_and_server_errors_return_null()
    {
        using var dir = new TempDir();
        using var broken = new FakeHandler(_ => FakeHandler.Json("{not json"));
        var client = Samples.Client(broken, dir.Path);
        Assert.Null(await client.GetFlagsAsync(CancellationToken.None));
        Assert.Null(await client.EnsureInstallTokenAsync(CancellationToken.None));
        Assert.Null(await client.DownloadLatestPackAsync(0, CancellationToken.None));

        using var err = new FakeHandler(_ => FakeHandler.Json("{}", HttpStatusCode.InternalServerError));
        var client2 = Samples.Client(err, dir.Path);
        Assert.Null(await client2.GetFlagsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Download_pack_returns_bytes_only_when_newer_and_same_host()
    {
        using var dir = new TempDir();
        using var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/v1/pack/latest" => FakeHandler.Json("""{"version":4,"packUrl":"/v1/pack/4/pack.json","sigUrl":"/v1/pack/4/pack.sig"}"""),
            "/v1/pack/4/pack.json" => FakeHandler.Json("{\"format\":1}"),
            "/v1/pack/4/pack.sig" => FakeHandler.Json("{\"sig\":1}"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var client = Samples.Client(handler, dir.Path);

        Assert.Null(await client.DownloadLatestPackAsync(4, CancellationToken.None));
        var got = await client.DownloadLatestPackAsync(3, CancellationToken.None);
        Assert.NotNull(got);
        Assert.Equal("{\"format\":1}", System.Text.Encoding.UTF8.GetString(got.Value.Pack));
        Assert.Equal("{\"sig\":1}", got.Value.Sig);

        using var evil = new FakeHandler(_ =>
            FakeHandler.Json("""{"version":9,"packUrl":"https://evil.test/p","sigUrl":"https://evil.test/s"}"""));
        Assert.Null(await Samples.Client(evil, dir.Path).DownloadLatestPackAsync(0, CancellationToken.None));
        Assert.Single(evil.Requests);
    }

    [Fact]
    public async Task Install_token_is_saved_and_reused()
    {
        using var dir = new TempDir();
        using var handler = new FakeHandler(_ => InstallOk());
        var client = Samples.Client(handler, dir.Path);

        Assert.Equal("tok_0123456789abcdef0123", await client.EnsureInstallTokenAsync(CancellationToken.None));
        Assert.Equal("tok_0123456789abcdef0123", await Samples.Client(handler, dir.Path).EnsureInstallTokenAsync(CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Flags_cached_for_60s_then_refetched()
    {
        using var dir = new TempDir();
        var time = new ManualTime();
        using var handler = new FakeHandler(_ => FakeHandler.Json(Samples.FlagsJson));
        using var flags = new CachedFlags(Samples.Client(handler, dir.Path, time: time), dir.Path, time);

        await flags.RefreshAsync(CancellationToken.None);
        time.Advance(TimeSpan.FromSeconds(30));
        await flags.RefreshAsync(CancellationToken.None);
        Assert.Single(handler.Requests);

        time.Advance(TimeSpan.FromSeconds(31));
        await flags.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("startup.disable", Assert.Single(flags.Current!.SuspendedBrickIds));
        Assert.True(flags.Current.Flags["labs"]);
    }

    [Fact]
    public async Task Last_known_flags_survive_restart()
    {
        using var dir = new TempDir();
        var time = new ManualTime();
        using (var ok = new FakeHandler(_ => FakeHandler.Json(Samples.FlagsJson)))
        {
            using var first = new CachedFlags(Samples.Client(ok, dir.Path, time: time), dir.Path, time);
            await first.RefreshAsync(CancellationToken.None);
        }

        time.Advance(TimeSpan.FromHours(2));
        using var down = new FakeHandler(_ => throw new HttpRequestException("offline"));
        using var second = new CachedFlags(Samples.Client(down, dir.Path, time: time), dir.Path, time);

        Assert.Equal("startup.disable", Assert.Single(second.Current!.SuspendedBrickIds));
        await second.RefreshAsync(CancellationToken.None);
        Assert.Equal("startup.disable", Assert.Single(second.Current!.SuspendedBrickIds));
    }

    [Fact]
    public void Consent_is_off_by_default_and_persists()
    {
        using var dir = new TempDir();
        var store = new FileConsentStore(dir.Path);
        Assert.False(store.TelemetryEnabled);
        store.TelemetryEnabled = true;
        Assert.True(new FileConsentStore(dir.Path).TelemetryEnabled);
    }
}
