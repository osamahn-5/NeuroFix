using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Sections.Performance.Tests.Fixes;

public sealed class PowerPlanBrickTests
{
    [Fact]
    public async Task Power_plan_rollback_restores_previous()
    {
        var api = new FakePowerApi(PowerSchemes.PowerSaver);
        var brick = new PowerPlanBrick(api, TimeProvider.System);
        var args = new Dictionary<string, string> { ["scheme"] = "high_performance" };

        var snapshot = await brick.CaptureAsync(args, CancellationToken.None);
        var applied = await brick.ApplyAsync(args, CancellationToken.None);

        Assert.True(applied.Succeeded);
        Assert.Equal(PowerSchemes.HighPerformance, api.Active);

        var rolledBack = await brick.RollbackAsync(snapshot, CancellationToken.None);

        Assert.True(rolledBack.Succeeded);
        Assert.Equal(PowerSchemes.PowerSaver, api.Active);
    }

    [Fact]
    public async Task Balanced_uses_known_guid()
    {
        var api = new FakePowerApi(PowerSchemes.PowerSaver);
        var brick = new PowerPlanBrick(api, TimeProvider.System);

        await brick.ApplyAsync(new Dictionary<string, string> { ["scheme"] = "balanced" }, CancellationToken.None);

        Assert.Equal(new Guid("381b4222-f694-41f0-9685-ff5bb260df2e"), api.Active);
    }

    [Fact]
    public async Task Unknown_scheme_is_rejected_without_change()
    {
        var api = new FakePowerApi(PowerSchemes.Balanced);
        var brick = new PowerPlanBrick(api, TimeProvider.System);

        var outcome = await brick.ApplyAsync(new Dictionary<string, string> { ["scheme"] = "power_saver" }, CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal(FixErrorKeys.ParamNotAllowed, outcome.MessageKey);
        Assert.Equal(0, api.SetCalls);
    }

    [Fact]
    public async Task Tampered_snapshot_is_rejected_without_change()
    {
        var api = new FakePowerApi(PowerSchemes.Balanced);
        var brick = new PowerPlanBrick(api, TimeProvider.System);

        var wrongBrick = new Snapshot("perf.other", DateTimeOffset.UtcNow, new Dictionary<string, string> { ["previous"] = PowerSchemes.PowerSaver.ToString() });
        var garbage = new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["previous"] = "powercfg /s x" });
        var empty = new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["previous"] = string.Empty });

        foreach (var snapshot in new[] { wrongBrick, garbage, empty })
        {
            var outcome = await brick.RollbackAsync(snapshot, CancellationToken.None);
            Assert.False(outcome.Succeeded);
            Assert.Equal(PerformanceFixKeys.SnapshotInvalid, outcome.MessageKey);
        }

        Assert.Equal(0, api.SetCalls);
    }

    [Fact]
    public void Real_power_api_reads_active_scheme_without_changing_it()
    {
        // قراءة فقط: لا نغيّر خطة الطاقة الحقيقية في الاختبارات.
        var ok = new PowerSchemeApi().TryGetActiveScheme(out var scheme);
        if (ok)
        {
            Assert.NotEqual(Guid.Empty, scheme);
        }
    }
}
