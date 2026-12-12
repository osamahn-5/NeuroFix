using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Tests.Execution;

public sealed class InMemoryAuditLog : IAuditLog
{
    private readonly List<AuditEntry> _entries = [];

    public IReadOnlyList<AuditEntry> Entries => _entries;

    public Task InitializeAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<long> AppendAsync(AuditEntry entry, CancellationToken ct)
    {
        var id = _entries.Count + 1L;
        _entries.Add(entry with { Id = id });
        return Task.FromResult(id);
    }

    public Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AuditEntry>>(_entries.AsEnumerable().Reverse().Take(limit).ToList());
}
