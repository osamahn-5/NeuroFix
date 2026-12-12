using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Tests.Execution;

public sealed class PlanExecutorTests
{
    private static readonly string[] AllIds = ["a", "b", "c", "d"];

    private readonly List<string> _calls = [];
    private readonly InMemoryAuditLog _log = new();

    private PlanExecutor Create(params ScriptedBrick[] bricks) =>
        new(new FixRegistry(bricks), _log, TimeProvider.System);

    private ScriptedBrick Brick(string id) => new(id, _calls);

    private static FixPlan Plan(params string[] ids) =>
        new("plan-1", ids.Select(i => new FixStep(i, new Dictionary<string, string>())).ToList(), "reason");

    [Fact]
    public async Task Rejected_plan_runs_nothing_and_logs_rejected()
    {
        var executor = Create(Brick("a"));

        var result = await executor.ExecuteAsync(Plan("a", "unknown"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(FixErrorKeys.PlanUnknownBrick, result.RejectKey);
        Assert.Empty(_calls);
        var entry = Assert.Single(_log.Entries);
        Assert.Equal(AuditOutcome.Rejected, entry.Outcome);
        Assert.Equal(FixErrorKeys.PlanUnknownBrick, entry.ReasonKey);
    }

    [Fact]
    public async Task Successful_plan_applies_all_steps_and_logs_snapshots()
    {
        var executor = Create(Brick("a"), Brick("b"));

        var result = await executor.ExecuteAsync(Plan("a", "b"), CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.False(result.RolledBack);
        Assert.All(result.Steps, s => Assert.Equal(AuditOutcome.Applied, s.Outcome));
        Assert.Equal(2, _log.Entries.Count);
        Assert.All(_log.Entries, e => Assert.NotNull(e.SnapshotJson));
    }

    [Fact]
    public async Task Failure_at_step3_rolls_back_2_then_1_and_skips_4()
    {
        var executor = Create(Brick("a"), Brick("b"), new ScriptedBrick("c", _calls) { ApplyFails = true }, Brick("d"));

        var result = await executor.ExecuteAsync(Plan(AllIds[0], AllIds[1], AllIds[2], AllIds[3]), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.True(result.RolledBack);
        Assert.Equal(
            ["capture:a", "apply:a", "capture:b", "apply:b", "capture:c", "apply:c", "rollback:b:v-b", "rollback:a:v-a"],
            _calls);
        Assert.Equal(
            [AuditOutcome.RolledBack, AuditOutcome.RolledBack, AuditOutcome.Failed, AuditOutcome.Skipped],
            result.Steps.Select(s => s.Outcome).ToArray());
        Assert.DoesNotContain("apply:d", _calls);
        Assert.Equal(AuditOutcome.Skipped, _log.Entries[^1].Outcome);
    }

    [Fact]
    public async Task Exception_in_apply_treated_as_failure()
    {
        var executor = Create(Brick("a"), new ScriptedBrick("b", _calls) { ApplyThrows = true });

        var result = await executor.ExecuteAsync(Plan("a", "b"), CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.True(result.RolledBack);
        Assert.Equal(ExecutionKeys.Exception, result.Steps[1].MessageKey);
        Assert.Contains("rollback:a:v-a", _calls);
    }

    [Fact]
    public async Task Not_reversible_rollback_is_skipped_not_failure()
    {
        var a = new ScriptedBrick("a", _calls) { RollbackSucceeds = false, RollbackKey = ExecutionKeys.NotReversible };
        var executor = Create(a, new ScriptedBrick("b", _calls) { ApplyFails = true });

        var result = await executor.ExecuteAsync(Plan("a", "b"), CancellationToken.None);

        Assert.Equal(AuditOutcome.Skipped, result.Steps[0].Outcome);
        Assert.Contains(_log.Entries, e => e.BrickId == "a" && e.Outcome == AuditOutcome.Skipped);
        Assert.DoesNotContain(_log.Entries, e => e.BrickId == "a" && e.Outcome == AuditOutcome.Failed);
    }

    [Fact]
    public async Task Rollback_by_plan_id_uses_logged_snapshots_in_reverse()
    {
        var executor = Create(Brick("a"), Brick("b"), Brick("c"));
        await executor.ExecuteAsync(Plan("a", "b", "c"), CancellationToken.None);
        _calls.Clear();

        var result = await executor.RollbackAsync("plan-1", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.True(result.RolledBack);
        Assert.Equal(["rollback:c:v-c", "rollback:b:v-b", "rollback:a:v-a"], _calls);
        Assert.Equal(3, _log.Entries.Count(e => e.Outcome == AuditOutcome.RolledBack));

        // التراجع مرة ثانية لا يكرر شيئاً.
        _calls.Clear();
        var again = await executor.RollbackAsync("plan-1", CancellationToken.None);
        Assert.Empty(_calls);
        Assert.Equal(ExecutionKeys.NothingToRollback, again.RejectKey);
    }

    [Fact]
    public async Task Rollback_of_unknown_plan_reports_nothing_to_rollback()
    {
        var executor = Create(Brick("a"));

        var result = await executor.RollbackAsync("nope", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(ExecutionKeys.NothingToRollback, result.RejectKey);
    }
}
