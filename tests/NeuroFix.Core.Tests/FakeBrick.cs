using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Tests;

/// <summary>لبنة وهمية للاختبار فقط — لا تلمس الجهاز.</summary>
public sealed class FakeBrick : IFixBrick
{
    public FakeBrick(
        string id,
        FixLevel level = FixLevel.Safe,
        bool requiresAdmin = false,
        IReadOnlyList<FixParameterSpec>? parameters = null)
    {
        Id = id;
        Level = level;
        RequiresAdmin = requiresAdmin;
        Parameters = parameters ?? [];
    }

    public string Id { get; }

    public FixLevel Level { get; }

    public bool RequiresAdmin { get; }

    public IReadOnlyList<FixParameterSpec> Parameters { get; }

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
        Task.FromResult(new Snapshot(Id, DateTimeOffset.UnixEpoch, args));

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
        Task.FromResult(new FixOutcome(true, "fake.applied"));

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct) =>
        Task.FromResult(new FixOutcome(true, "fake.rolled_back"));
}
