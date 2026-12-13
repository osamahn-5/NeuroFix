namespace NeuroFix.Cloud;

/// <summary>موافقة المستخدم على مشاركة النتائج المجهولة. افتراضياً مطفأة وتُحفظ محلياً.</summary>
public interface IConsentStore
{
    bool TelemetryEnabled { get; set; }
}
