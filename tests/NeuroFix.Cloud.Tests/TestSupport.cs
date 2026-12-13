using System.Net;
using System.Text;

namespace NeuroFix.Cloud.Tests;

internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

    public List<string> Requests { get; } = [];

    public List<string> Bodies { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
        if (request.Content is not null)
        {
            Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
        }

        return _respond(request);
    }

    public static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 13, 10, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class MemoryConsent : IConsentStore
{
    public bool TelemetryEnabled { get; set; }
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "nf-cloud-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // تنظيف مؤقتات الاختبار فقط.
        }
    }
}

internal static class Samples
{
    public const string InstallId = "abcdefghijklmnop0123456789";

    public const string FlagsJson =
        """{"suspended":{"brickIds":["startup.disable"],"recipeIds":[]},"flags":{"labs":true},"minAppVersion":"0.1.0","ttlSeconds":60}""";

    public static TelemetryEvent? Event(
        string signature = "rule.high_ram",
        string metric = "boot_seconds",
        string[]? bricks = null,
        string? recipe = null) =>
        TelemetrySanitizer.Build(
            InstallId, "0.1.0", 3, 26100, "x64", HardwareClass.Laptop, signature,
            recipe, bricks ?? (recipe is null ? ["temp.clean"] : null), recipe is null ? null : 2, metric,
            42.5, 31.0, TelemetryOutcome.Improved, new DateTimeOffset(2026, 12, 13, 17, 45, 0, TimeSpan.Zero));

    public static CloudClient Client(FakeHandler h, string dir, IConsentStore? consent = null, TimeProvider? time = null) =>
        new(new HttpClient(h), new CloudOptions(new Uri("https://api.example.test/"), TimeSpan.FromSeconds(5)), dir,
            consent ?? new MemoryConsent { TelemetryEnabled = true }, time);
}
