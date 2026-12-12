using NeuroFix.Core.Contracts;

namespace NeuroFix.Elevated.Tests;

/// <summary>لبنة وهمية قابلة للبرمجة للاختبار فقط — لا تلمس الجهاز. تسجّل كل استدعاء في <see cref="Calls"/>.</summary>
public sealed class ScriptedBrick : IFixBrick
{
    private readonly List<string> _calls;

    public ScriptedBrick(
        string id,
        List<string> calls,
        bool requiresAdmin = true,
        IReadOnlyList<FixParameterSpec>? parameters = null)
    {
        Id = id;
        _calls = calls;
        RequiresAdmin = requiresAdmin;
        Parameters = parameters ?? [];
    }

    public string Id { get; }

    public FixLevel Level => FixLevel.Safe;

    public bool RequiresAdmin { get; }

    public IReadOnlyList<FixParameterSpec> Parameters { get; }

    public bool FailApply { get; init; }

    public bool ThrowOnApply { get; init; }

    public string? RollbackFailureKey { get; init; }

    public IReadOnlyList<string> Calls => _calls;

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        _calls.Add("capture:" + Id);
        var state = new Dictionary<string, string>(StringComparer.Ordinal) { ["before"] = Id + "-state" };
        return Task.FromResult(new Snapshot(Id, DateTimeOffset.UnixEpoch, state));
    }

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        _calls.Add("apply:" + Id);
        if (ThrowOnApply)
        {
            throw new InvalidOperationException("secret detail that must not leak");
        }

        return Task.FromResult(FailApply ? new FixOutcome(false, "fake.failed") : new FixOutcome(true, "fake.applied"));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct)
    {
        _calls.Add("rollback:" + Id + ":" + snapshot.State["before"]);
        return Task.FromResult(RollbackFailureKey is null
            ? new FixOutcome(true, "fake.rolled_back")
            : new FixOutcome(false, RollbackFailureKey));
    }
}
