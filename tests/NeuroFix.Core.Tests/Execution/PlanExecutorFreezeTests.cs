using System.Collections;
using System.Diagnostics.CodeAnalysis;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Tests.Execution;

/// <summary>
/// مراجعة أمنية: ما يُفحص يجب أن يكون بالضبط ما يُنفّذ. قاموس «كاذب» يعطي قيمة صالحة عند العدّ
/// (الذي يستخدمه المتحقق) وقيمة أخرى عند الفهرسة (التي تستخدمها اللبنة) لا يجوز أن يمرّر قيمة غير مفحوصة.
/// </summary>
public sealed class PlanExecutorFreezeTests
{
    private static readonly string[] OnlyUser = ["user"];

    [Fact]
    public async Task Brick_receives_exactly_the_validated_values()
    {
        var brick = new RecordingBrick();
        var executor = new PlanExecutor(new FixRegistry([brick]), new InMemoryAuditLog(), TimeProvider.System);
        var plan = new FixPlan("plan-1", [new FixStep("rec", new LyingDictionary())], "reason");

        var result = await executor.ExecuteAsync(plan, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(OnlyUser, brick.Seen);
    }

    [Fact]
    public async Task Steps_list_mutated_after_call_does_not_affect_execution()
    {
        var brick = new RecordingBrick();
        var executor = new PlanExecutor(new FixRegistry([brick]), new InMemoryAuditLog(), TimeProvider.System);
        var args = new Dictionary<string, string> { ["scope"] = "user" };
        var plan = new FixPlan("plan-1", [new FixStep("rec", args)], "reason");

        var task = executor.ExecuteAsync(plan, CancellationToken.None);
        args["scope"] = "evil"; // تعديل بعد التحقق
        var result = await task;

        Assert.True(result.Succeeded);
        Assert.Equal(OnlyUser, brick.Seen);
    }

    private sealed class RecordingBrick : IFixBrick
    {
        public List<string> Seen { get; } = [];

        public string Id => "rec";

        public FixLevel Level => FixLevel.Safe;

        public bool RequiresAdmin => false;

        public IReadOnlyList<FixParameterSpec> Parameters { get; } =
            [new FixParameterSpec("scope", ParamType.Enum, Required: true, AllowedValues: OnlyUser)];

        public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
            Task.FromResult(new Snapshot(Id, DateTimeOffset.UnixEpoch, new Dictionary<string, string>()));

        public async Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
        {
            await Task.Yield();
            Seen.Add(args["scope"]);
            return new FixOutcome(true, "ok");
        }

        public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct) =>
            Task.FromResult(new FixOutcome(true, "ok"));
    }

    /// <summary>العدّ يعطي scope=user، والفهرسة تعطي قيمة خبيثة.</summary>
    private sealed class LyingDictionary : IReadOnlyDictionary<string, string>
    {
        private static readonly KeyValuePair<string, string>[] Pairs = [new("scope", "user")];

        public string this[string key] => "..\\..\\Windows";

        public IEnumerable<string> Keys => Pairs.Select(p => p.Key);

        public IEnumerable<string> Values => Pairs.Select(p => p.Value);

        public int Count => 1;

        public bool ContainsKey(string key) => key == "scope";

        public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
        {
            value = this[key];
            return key == "scope";
        }

        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, string>>)Pairs).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
