namespace NeuroFix.Cloud;

/// <summary>
/// عميل السحابة. كل الأخطاء (شبكة، مهلة، JSON معطوب) تُبتلع وتُسجَّل محلياً؛
/// تعيد الدوال <c>null</c> أو <c>false</c> ولا يصل أي استثناء للواجهة.
/// </summary>
public interface ICloudClient
{
    Task<string?> EnsureInstallTokenAsync(CancellationToken ct);

    Task<FlagsSnapshot?> GetFlagsAsync(CancellationToken ct);

    /// <summary>يجلب أحدث حزمة إن كانت أحدث من المثبتة؛ التحقق من توقيعها مسؤولية المستدعي (PackVerifier).</summary>
    Task<(byte[] Pack, string Sig)?> DownloadLatestPackAsync(int installedVersion, CancellationToken ct);

    /// <summary>يرسل القياس المجهول؛ لا يرسل شيئاً إن كانت الموافقة مطفأة.</summary>
    Task<bool> SendTelemetryAsync(IReadOnlyList<TelemetryEvent> events, CancellationToken ct);
}
