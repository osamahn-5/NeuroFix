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
}
