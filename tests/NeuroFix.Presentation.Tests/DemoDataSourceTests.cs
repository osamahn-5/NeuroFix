namespace NeuroFix.Presentation.Tests;

public class DemoDataSourceTests
{
    private static readonly DemoDataSource Source = new();

    [Fact]
    public async Task Demo_source_matches_design_values()
    {
        var home = await Source.GetHomeAsync(CancellationToken.None);
        var perf = await Source.GetPerformanceAsync(CancellationToken.None);
        var plan = await Source.GetProposedPlanAsync(CancellationToken.None);

        Assert.Equal(82, home.Health.Score);
        Assert.Equal(5, home.Health.Issues);
        Assert.Equal(1, home.Health.Critical);
        Assert.Equal(3, home.Health.SafeFixes);
        Assert.NotNull(home.TopCause);
        Assert.Equal(0.78, home.TopCause.Confidence);
        Assert.Equal(3, home.Changes.Count);
        Assert.Equal(4, perf.Metrics.Count);
        Assert.Equal(2, perf.Causes.Count);
        Assert.Equal(3, perf.Issues.Count);
        Assert.Equal(3, perf.SafeFixCount);
        Assert.Equal(3, plan.Steps.Count);
        Assert.True(plan.NeedsUac);
        Assert.True(plan.Steps[2].RequiresAdmin);
    }

    [Fact]
    public async Task Dry_run_never_reports_after_values()
    {
        var dry = await Source.ExecuteProposedPlanAsync(true, CancellationToken.None);
        var real = await Source.ExecuteProposedPlanAsync(false, CancellationToken.None);

        Assert.All(dry.Metrics, m => Assert.True(m.Pending && m.AfterText is null));
        Assert.Contains(real.Metrics, m => m.Pending);
        Assert.Contains(real.Metrics, m => !m.Pending && m.AfterText is not null);
    }

    [Theory]
    [InlineData("all", 5)]
    [InlineData("ok", 3)]
    [InlineData("rolled_back", 1)]
    [InlineData("rejected", 1)]
    [InlineData("nonsense", 0)]
    public async Task Log_filter_keys_filter_rows(string key, int expected)
    {
        var rows = await Source.GetLogAsync(key, CancellationToken.None);

        Assert.Equal(expected, rows.Count);
    }

    [Fact]
    public async Task Every_resource_key_used_by_models_exists_in_arabic_and_english()
    {
        var home = await Source.GetHomeAsync(CancellationToken.None);
        var perf = await Source.GetPerformanceAsync(CancellationToken.None);
        var result = await Source.ExecuteProposedPlanAsync(false, CancellationToken.None);
        var dry = await Source.ExecuteProposedPlanAsync(true, CancellationToken.None);
        var log = await Source.GetLogAsync("all", CancellationToken.None);

        var keys = new HashSet<string>(StringComparer.Ordinal) { home.Health.BandKey, "Nav_" + home.TopCauseSectionKey };
        keys.Add(home.TopCause!.ImpactKey);
        foreach (var c in perf.Causes)
        {
            keys.Add(c.ImpactKey);
        }

        foreach (var m in perf.Metrics)
        {
            keys.Add(m.TitleKey);
        }

        foreach (var i in perf.Issues)
        {
            keys.Add(i.ActionKey);
        }

        foreach (var m in result.Metrics.Concat(dry.Metrics))
        {
            keys.Add(m.TitleKey);
        }

        foreach (var r in log)
        {
            keys.Add(r.OutcomeKey);
        }

        var ar = ResourceParityTests.Load("ar-SA");
        var en = ResourceParityTests.Load("en-US");
        Assert.All(keys, k => Assert.True(ar.ContainsKey(k) && en.ContainsKey(k), "مفتاح ناقص: " + k));
    }
}
