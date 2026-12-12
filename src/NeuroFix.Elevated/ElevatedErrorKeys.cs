namespace NeuroFix.Elevated;

/// <summary>مفاتيح الرفض والرسائل الثابتة للمساعد بصلاحيات مدير (تُترجم في الواجهة).</summary>
public static class ElevatedErrorKeys
{
    public const string BadRequest = "elevated.bad_request";
    public const string BadPath = "elevated.bad_path";
    public const string TooLarge = "elevated.too_large";
    public const string NotAdminStep = "elevated.not_admin_step";

    /// <summary>تعذّر تهيئة سجل التدقيق؛ لا تنفيذ بلا سجل.</summary>
    public const string AuditUnavailable = "elevated.audit_unavailable";

    /// <summary>رمت اللبنة استثناءً؛ تُعامل كفشل (لا يُنقل نص الاستثناء).</summary>
    public const string StepException = "elevated.step_exception";

    /// <summary>خطوة لم تُنفّذ لأن خطوة سابقة فشلت.</summary>
    public const string StepNotRun = "elevated.step_not_run";

    /// <summary>من FixErrorKeys في المرحلة 1 (Task 2) — لبنة لا تدعم التراجع.</summary>
    public const string NotReversible = "fix.not_reversible";
}
