using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Tests.Execution;

/// <summary>لبنة قابلة للبرمجة: تسجّل استدعاءاتها في قائمة مشتركة ويمكن جعل Apply/Rollback تفشل أو ترمي.</summary>
public sealed class ScriptedBrick : IFixBrick
{
    private readonly List<string> _calls;

    public ScriptedBrick(string id, List<string> calls)
    {
        Id = id;
        _calls = calls;
    }

    public string Id { get; }

    public FixLevel Level => FixLevel.Safe;

    public bool RequiresAdmin => false;

    public IReadOnlyList<FixParameterSpec> Parameters { get; } = [];

    public bool ApplyFails { get; init; }

    public bool ApplyThrows { get; init; }

    public string RollbackKey { get; init; } = "fake.rolled_back";

    public bool RollbackSucceeds { get; init; } = true;

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        _calls.Add("capture:" + Id);
        return Task.FromResult(new Snapshot(Id, DateTimeOffset.UnixEpoch, new Dictionary<string, string> { ["old"] = "v-" + Id }));
    }

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        _calls.Add("apply:" + Id);
        if (ApplyThrows)
        {
            throw new InvalidOperationException("boom");
        }

        return Task.FromResult(new FixOutcome(!ApplyFails, ApplyFails ? "fake.apply_failed" : "fake.applied"));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct)
    {
        _calls.Add("rollback:" + Id + ":" + snapshot.State["old"]);
        return Task.FromResult(new FixOutcome(RollbackSucceeds, RollbackKey));
    }
}
