using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Execution;

/// <summary>نتيجة خطوة واحدة في خطة بعد انتهاء التنفيذ (الحالة النهائية للخطوة).</summary>
public sealed record StepResult(int StepIndex, string BrickId, AuditOutcome Outcome, string MessageKey);

/// <summary>
/// نتيجة خطة كاملة.
/// <see cref="RolledBack"/> = true إذا جرى تراجع عن خطوة واحدة على الأقل ولم يفشل أي تراجع.
/// <see cref="RejectKey"/> يُملأ عند رفض الخطة قبل التنفيذ (أو عند عدم وجود ما يُتراجع عنه).
/// </summary>
public sealed record PlanResult(
    string PlanId,
    bool Succeeded,
    bool RolledBack,
    string? RejectKey,
    IReadOnlyList<StepResult> Steps);

/// <summary>مفاتيح رسائل المنفّذ.</summary>
public static class ExecutionKeys
{
    public const string Exception = "exec.exception";
    public const string Cancelled = "exec.cancelled";
    public const string SkippedAfterFailure = "exec.skipped_after_failure";
    public const string RollbackFailed = "exec.rollback_failed";
    public const string NothingToRollback = "exec.nothing_to_rollback";
    public const string SnapshotInvalid = "exec.snapshot_invalid";
    public const string NotReversible = "fix.not_reversible";
}
