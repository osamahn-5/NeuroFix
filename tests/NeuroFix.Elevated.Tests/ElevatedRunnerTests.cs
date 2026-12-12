using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Elevated.Tests;

public class ElevatedRunnerTests
{
    private const string RequestId = "0123456789abcdef0123456789abcdef";

    private static readonly string[] AllowedScopes = ["windows_temp"];
    private static readonly FixParameterSpec[] ScopeSpecs = [new("scope", ParamType.Enum, AllowedValues: AllowedScopes)];

    private readonly List<string> _calls = [];
    private readonly CollectingAuditLog _log = new();

    private sealed class TestCatalog(params IFixBrick[] bricks) : IElevatedBrickCatalog
    {
        public IFixRegistry CreateRegistry() => new FixRegistry(bricks);
    }

    private sealed class FailingInitLog : IAuditLog
    {
        public Task InitializeAsync(CancellationToken ct) => throw new IOException("disk");

        public Task<long> AppendAsync(AuditEntry entry, CancellationToken ct) => Task.FromResult(0L);

        public Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AuditEntry>>([]);
    }

    private ScriptedBrick Admin(string id) => new(id, _calls);

    private ElevatedRunner Runner(params IFixBrick[] bricks) =>
        new(new TestCatalog(bricks), _log, TimeProvider.System);

    private static FixStep Step(string brickId, Dictionary<string, string>? args = null) =>
        new(brickId, args ?? new Dictionary<string, string>(StringComparer.Ordinal));

    private static string Request(params FixStep[] steps) =>
        ElevationEnvelope.Serialize(new ElevationRequest(1, new FixPlan("plan-1", steps, "reason.test"), RequestId));

    // الأحدث أولاً في السجل؛ نعيدها بالترتيب الزمني.
    private async Task<List<AuditEntry>> LoggedAsync()
    {
        var recent = await _log.RecentAsync(100, CancellationToken.None);
        return recent.Reverse().ToList();
    }

    private static void AssertRejected(ElevationResponse response, string key)
    {
        Assert.False(response.Accepted);
        Assert.Equal(key, response.RejectKey);
        Assert.Empty(response.Steps);
    }

    [Fact]
    public async Task Rejects_malformed_json()
    {
        var a = Admin("admin.a");
        var response = await Runner(a).RunAsync("{\"version\":1, not json", CancellationToken.None);

        AssertRejected(response, "elevated.bad_request");
        Assert.Equal(string.Empty, response.RequestId);
        Assert.Empty(_calls);
        var logged = Assert.Single(await LoggedAsync());
        Assert.Equal(AuditOutcome.Rejected, logged.Outcome);
        Assert.Equal("elevated.bad_request", logged.ReasonKey);
    }

    [Fact]
    public async Task Rejects_oversized_request()
    {
        var a = Admin("admin.a");
        var huge = new string(' ', ElevationEnvelope.MaxBytes) + Request(Step("admin.a"));

        var response = await Runner(a).RunAsync(huge, CancellationToken.None);

        AssertRejected(response, "elevated.too_large");
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task Oversized_by_utf8_bytes_rejected_even_if_char_count_small()
    {
        // 30000 حرف عربي = 60000 بايت؛ مع حرف ثلاثي البايت يتجاوز 64KB.
        var json = new string('ع', 30000) + new string('€', 2000);
        Assert.True(json.Length < ElevationEnvelope.MaxBytes);

        var response = await Runner(Admin("admin.a")).RunAsync(json, CancellationToken.None);

        AssertRejected(response, "elevated.too_large");
    }

    [Fact]
    public async Task Rejects_unknown_brick_and_runs_nothing()
    {
        var a = Admin("admin.a");
        var response = await Runner(a).RunAsync(Request(Step("admin.a"), Step("format.disk")), CancellationToken.None);

        AssertRejected(response, "plan.unknown_brick");
        Assert.Equal(RequestId, response.RequestId);
        Assert.Empty(_calls);
        var logged = Assert.Single(await LoggedAsync());
        Assert.Equal(AuditOutcome.Rejected, logged.Outcome);
        Assert.Equal("format.disk", logged.BrickId);
    }

    [Fact]
    public async Task Rejects_plan_with_non_admin_step()
    {
        var a = Admin("admin.a");
        var user = new ScriptedBrick("user.b", _calls, requiresAdmin: false);

        var response = await Runner(a, user).RunAsync(Request(Step("admin.a"), Step("user.b")), CancellationToken.None);

        AssertRejected(response, "elevated.not_admin_step");
        Assert.Empty(_calls);
        Assert.Equal(AuditOutcome.Rejected, Assert.Single(await LoggedAsync()).Outcome);
    }

    [Fact]
    public async Task Rejects_invalid_parameter_and_runs_nothing()
    {
        var a = new ScriptedBrick("admin.a", _calls, parameters: ScopeSpecs);
        var args = new Dictionary<string, string>(StringComparer.Ordinal) { ["scope"] = "C:\\Windows" };

        var response = await Runner(a).RunAsync(Request(Step("admin.a", args)), CancellationToken.None);

        AssertRejected(response, "param.not_allowed");
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task Rejects_unsupported_version()
    {
        var json = ElevationEnvelope.Serialize(
            new ElevationRequest(2, new FixPlan("plan-1", [Step("admin.a")], "reason.test"), RequestId));

        var response = await Runner(Admin("admin.a")).RunAsync(json, CancellationToken.None);

        AssertRejected(response, "elevated.bad_request");
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task Audit_unavailable_runs_nothing()
    {
        var runner = new ElevatedRunner(new TestCatalog(Admin("admin.a")), new FailingInitLog(), TimeProvider.System);

        var response = await runner.RunAsync(Request(Step("admin.a")), CancellationToken.None);

        AssertRejected(response, "elevated.audit_unavailable");
        Assert.Empty(_calls);
    }

    [Fact]
    public async Task Runs_valid_plan_and_logs_each_step()
    {
        var response = await Runner(Admin("admin.a"), Admin("admin.b"))
            .RunAsync(Request(Step("admin.a"), Step("admin.b")), CancellationToken.None);

        Assert.True(response.Accepted);
        Assert.Null(response.RejectKey);
        Assert.Equal(RequestId, response.RequestId);
        string[] expectedCalls = ["capture:admin.a", "apply:admin.a", "capture:admin.b", "apply:admin.b"];
        Assert.Equal(expectedCalls, _calls);

        Assert.Collection(
            response.Steps,
            s => Assert.Equal((0, "admin.a", AuditOutcome.Applied), (s.StepIndex, s.BrickId, s.Outcome)),
            s => Assert.Equal((1, "admin.b", AuditOutcome.Applied), (s.StepIndex, s.BrickId, s.Outcome)));
        Assert.All(response.Steps, s => Assert.Contains("-state", s.SnapshotJson, StringComparison.Ordinal));

        var logged = await LoggedAsync();
        Assert.Equal(2, logged.Count);
        Assert.All(logged, e =>
        {
            Assert.Equal("plan-1", e.PlanId);
            Assert.Equal(AuditOutcome.Applied, e.Outcome);
            Assert.NotNull(e.SnapshotJson);
        });
        string[] expectedIds = ["admin.a", "admin.b"];
        Assert.Equal(expectedIds, logged.Select(e => e.BrickId));
    }

    [Fact]
    public async Task Rolls_back_previous_steps_on_failure()
    {
        var c = new ScriptedBrick("admin.c", _calls) { FailApply = true };

        var response = await Runner(Admin("admin.a"), Admin("admin.b"), c, Admin("admin.d")).RunAsync(
            Request(Step("admin.a"), Step("admin.b"), Step("admin.c"), Step("admin.d")),
            CancellationToken.None);

        Assert.True(response.Accepted);
        string[] expectedCalls =
        [
            "capture:admin.a", "apply:admin.a",
            "capture:admin.b", "apply:admin.b",
            "capture:admin.c", "apply:admin.c",
            "rollback:admin.b:admin.b-state",
            "rollback:admin.a:admin.a-state",
        ];
        Assert.Equal(expectedCalls, _calls);
        Assert.DoesNotContain(_calls, x => x.EndsWith("admin.d", StringComparison.Ordinal));

        // الرد: الحالة النهائية لكل خطوة.
        var expectedFinal = new (int, string, AuditOutcome)[]
        {
            (0, "admin.a", AuditOutcome.RolledBack),
            (1, "admin.b", AuditOutcome.RolledBack),
            (2, "admin.c", AuditOutcome.Failed),
            (3, "admin.d", AuditOutcome.Skipped),
        };
        Assert.Equal(expectedFinal, response.Steps.Select(s => (s.StepIndex, s.BrickId, s.Outcome)));
        Assert.All(response.Steps, s => Assert.Null(s.SnapshotJson));

        // السجل: الترتيب الزمني الكامل.
        var expectedLog = new (string, AuditOutcome)[]
        {
            ("admin.a", AuditOutcome.Applied),
            ("admin.b", AuditOutcome.Applied),
            ("admin.c", AuditOutcome.Failed),
            ("admin.b", AuditOutcome.RolledBack),
            ("admin.a", AuditOutcome.RolledBack),
            ("admin.d", AuditOutcome.Skipped),
        };
        Assert.Equal(expectedLog, (await LoggedAsync()).Select(e => (e.BrickId, e.Outcome)));
    }

    [Fact]
    public async Task Exception_in_apply_is_failure_without_leaking_message()
    {
        var b = new ScriptedBrick("admin.b", _calls) { ThrowOnApply = true };

        var response = await Runner(Admin("admin.a"), b)
            .RunAsync(Request(Step("admin.a"), Step("admin.b")), CancellationToken.None);

        Assert.True(response.Accepted);
        var failed = Assert.Single(response.Steps, s => s.Outcome == AuditOutcome.Failed);
        Assert.Equal(ExecutionKeys.Exception, failed.MessageKey);
        Assert.Contains("rollback:admin.a:admin.a-state", _calls);
        Assert.DoesNotContain(
            await LoggedAsync(),
            e => e.ReasonKey.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Not_reversible_rollback_is_logged_skipped()
    {
        var a = new ScriptedBrick("admin.a", _calls) { RollbackFailureKey = "fix.not_reversible" };
        var b = new ScriptedBrick("admin.b", _calls) { FailApply = true };

        var response = await Runner(a, b).RunAsync(Request(Step("admin.a"), Step("admin.b")), CancellationToken.None);

        var first = response.Steps[0];
        Assert.Equal((0, AuditOutcome.Skipped, "fix.not_reversible"), (first.StepIndex, first.Outcome, first.MessageKey));
        Assert.Equal(AuditOutcome.Failed, response.Steps[1].Outcome);
    }

    [Fact]
    public async Task Cancelled_before_start_runs_nothing()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var response = await Runner(Admin("admin.a")).RunAsync(Request(Step("admin.a")), cts.Token);

        Assert.DoesNotContain(_calls, x => x.StartsWith("apply:", StringComparison.Ordinal));
        Assert.DoesNotContain(response.Steps, s => s.Outcome == AuditOutcome.Applied);
    }
}
