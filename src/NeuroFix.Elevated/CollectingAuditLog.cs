using NeuroFix.Core.Contracts;

namespace NeuroFix.Elevated;

/// <summary>
/// سجل تدقيق في الذاكرة للإضافة فقط. يستخدمه المساعد حتى لا يكتب بصلاحيات مدير في قاعدة بيانات
/// داخل مجلد يملكه المستخدم؛ النتائج تعود كاملة في الرد ليحفظها التطبيق في سجله.
/// </summary>
public sealed class CollectingAuditLog : IAuditLog
{
    private readonly List<AuditEntry> _entries = [];
    private readonly Lock _gate = new();
    private long _nextId = 1;

    public Task InitializeAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<long> AppendAsync(AuditEntry entry, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            var id = _nextId++;
            _entries.Add(entry with { Id = id });
            return Task.FromResult(id);
        }
    }

    public Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct)
    {
        lock (_gate)
        {
            var count = Math.Clamp(limit, 0, _entries.Count);
            var result = new AuditEntry[count];
            for (var i = 0; i < count; i++)
            {
                result[i] = _entries[_entries.Count - 1 - i];
            }

            return Task.FromResult<IReadOnlyList<AuditEntry>>(result);
        }
    }
}
