namespace NeuroFix.Core.Contracts;

/// <summary>نتيجة عملية مسجّلة في سجل التدقيق.</summary>
public enum AuditOutcome
{
    Applied,
    Failed,
    RolledBack,
    Skipped,
    Rejected,
}

/// <summary>إدخال واحد في سجل التدقيق.</summary>
public sealed record AuditEntry(
    long Id,
    DateTimeOffset At,
    string PlanId,
    string BrickId,
    string ArgsJson,
    AuditOutcome Outcome,
    string ReasonKey,
    string? SnapshotJson);

/// <summary>سجل تدقيق للإضافة فقط: لا تعديل ولا حذف.</summary>
public interface IAuditLog
{
    Task InitializeAsync(CancellationToken ct);

    /// <summary>يتجاهل <c>entry.Id</c> ويعيد المعرّف الجديد.</summary>
    Task<long> AppendAsync(AuditEntry entry, CancellationToken ct);

    /// <summary>الأحدث أولاً.</summary>
    Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct);
}
