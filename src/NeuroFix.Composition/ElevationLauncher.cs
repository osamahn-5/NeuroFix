using NeuroFix.Core.Execution;

namespace NeuroFix.Composition;

/// <summary>حالة تشغيل المساعد بصلاحيات مدير.</summary>
public enum ElevationLaunchStatus
{
    /// <summary>عاد المساعد برد صالح (قد يكون رفضاً).</summary>
    Completed,

    /// <summary>المستخدم رفض نافذة UAC؛ لم يُنفَّذ شيء.</summary>
    Cancelled,

    /// <summary>تعذّر التشغيل أو لم يعد رد صالح.</summary>
    Failed,
}

/// <summary>نتيجة تشغيل المساعد. <see cref="Response"/> موجود فقط مع <see cref="ElevationLaunchStatus.Completed"/>.</summary>
public sealed record ElevationLaunchResult(ElevationLaunchStatus Status, ElevationResponse? Response, string? ErrorKey);

/// <summary>
/// يشغّل خطوات المدير كلها في دفعة واحدة عبر <c>NeuroFix.Elevated.exe</c>.
/// الطلب يحمل الخطة فقط (لبنات + معاملات)؛ المساعد يعيد التحقق منها بنفسه.
/// </summary>
public interface IElevationLauncher
{
    Task<ElevationLaunchResult> RunAsync(ElevationRequest request, CancellationToken ct);
}

/// <summary>مفاتيح رسائل جهة التطبيق عند تشغيل المساعد.</summary>
public static class ElevationKeys
{
    public const string Cancelled = "elevated.cancelled";
    public const string NoResponse = "elevated.no_response";
    public const string HelperMissing = "elevated.helper_missing";
    public const string LaunchFailed = "elevated.launch_failed";
    public const string BadResponse = "elevated.bad_response";
}
