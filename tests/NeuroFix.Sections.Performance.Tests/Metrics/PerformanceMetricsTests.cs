using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Metrics;
using NeuroFix.Sections.Performance.Scanners;
using NeuroFix.Sections.Performance.Tests.Scanners;

namespace NeuroFix.Sections.Performance.Tests.Metrics;

public class PerformanceMetricsTests
{
    private sealed class FakeCollector(params Evidence[] evidence) : IEvidenceCollector
    {
        public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Evidence>>(evidence);
    }

    private static Evidence TempEvidence(string scope, long bytes) => new(
        "temp.size:" + scope,
        SectionId.Performance,
        "temp.size",
        scope,
        new Dictionary<string, string>
        {
            ["scope"] = scope,
            ["bytes"] = bytes.ToString(CultureInfo.InvariantCulture),
            ["fileCount"] = "1",
        },
        DateTimeOffset.UnixEpoch);

    private static async Task<IReadOnlyList<Evidence>> StartupEvidence(params StartupItem[] items) =>
        await new StartupScanner(new FakeStartup(items), TimeProvider.System).CollectAsync(CancellationToken.None);

    private const long Mb = 1024L * 1024;

    [Fact]
    public async Task Temp_user_mb_from_injected_sizes()
    {
        var sampler = new TempSizeSampler(
            PerformanceMetricKeys.TempUserMb,
            ["user_temp"],
            new FakeCollector(TempEvidence("user_temp", 300 * Mb), TempEvidence("windows_temp", 999 * Mb)));

        Assert.Equal(300d, await sampler.SampleAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Temp_system_mb_sums_windows_temp_and_update_cache()
    {
        var sampler = new TempSizeSampler(
            PerformanceMetricKeys.TempSystemMb,
            ["windows_temp", "update_cache"],
            new FakeCollector(
                TempEvidence("user_temp", 999 * Mb),
                TempEvidence("windows_temp", 100 * Mb),
                TempEvidence("update_cache", 50 * Mb)));

        Assert.Equal(150d, await sampler.SampleAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Startup_count_excludes_essential_and_disabled()
    {
        var evidence = await StartupEvidence(
            new StartupItem("SecurityHealth", "HKLM_Run", true),
            new StartupItem("Spotify", "HKCU_Run", true),
            new StartupItem("Steam", "HKCU_Run", true),
            new StartupItem("Discord", "HKCU_Run", false));
        var sampler = new StartupCountSampler(new FakeCollector([.. evidence]));

        Assert.Equal(2d, await sampler.SampleAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("PowerSaver", 1d)]
    [InlineData("Balanced", 0d)]
    [InlineData("HighPerformance", 0d)]
    [InlineData("Other", 0d)]
    public async Task Power_saver_active_is_1_only_for_power_saver(string scheme, double expected)
    {
        var evidence = new Evidence(
            "power.plan",
            SectionId.Performance,
            "power.plan",
            scheme,
            new Dictionary<string, string> { ["scheme"] = scheme },
            DateTimeOffset.UnixEpoch);
        var sampler = new PowerSaverSampler(new FakeCollector(evidence));

        Assert.Equal(expected, await sampler.SampleAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Power_saver_unreadable_plan_throws_not_zero()
    {
        var sampler = new PowerSaverSampler(new FakeCollector());

        await Assert.ThrowsAsync<InvalidOperationException>(() => sampler.SampleAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Startup_item_has_essential_field()
    {
        var evidence = await StartupEvidence(
            new StartupItem("SecurityHealth", "HKLM_Run", true),
            new StartupItem("Spotify", "HKCU_Run", true));

        var items = evidence.Where(e => e.Kind == "startup.item").ToList();
        Assert.Equal("true", items.Single(e => e.Data["name"] == "SecurityHealth").Data["essential"]);
        Assert.Equal("false", items.Single(e => e.Data["name"] == "Spotify").Data["essential"]);
    }

    [Fact]
    public void All_metric_directions_lower_is_better()
    {
        var all = PerformanceMetrics.CreateAll();

        Assert.Equal(
            new[]
            {
                PerformanceMetricKeys.TempUserMb,
                PerformanceMetricKeys.TempSystemMb,
                PerformanceMetricKeys.StartupEnabledCount,
                PerformanceMetricKeys.PowerSaverActive,
            },
            all.Select(s => s.Metric.Key).ToArray());
        Assert.All(all, s => Assert.Equal(Direction.LowerIsBetter, s.Metric.Direction));
    }
}
