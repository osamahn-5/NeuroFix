using System.Diagnostics.CodeAnalysis;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;

namespace NeuroFix.Core.Knowledge;

/// <summary>
/// «حزمة المعرفة» (العقد 1، الإصدار 1): قواعد التشخيص والوصفات وقائمة الإيقاف.
/// لا تُنشأ من بيانات خارجية إلا عبر <see cref="PackVerifier"/> بعد التحقق من التوقيع.
/// </summary>
public sealed record KnowledgePack(
    int Format,
    int Version,
    DateTimeOffset CreatedAt,
    string MinAppVersion,
    IReadOnlyList<DiagnosisRule> Rules,
    IReadOnlyList<Recipe> Recipes,
    Suspensions Suspended,
    string? Notes);

/// <summary>اللبنات والوصفات الموقوفة: لا تُنفَّذ أبداً حتى لو اقترحها التشخيص.</summary>
public sealed record Suspensions(IReadOnlyList<string> BrickIds, IReadOnlyList<string> RecipeIds)
{
    public static Suspensions None { get; } = new([], []);
}

/// <summary>مفتاح عام موثوق (P-256) بصيغة SubjectPublicKeyInfo DER.</summary>
/// <param name="KeyId">أول 8 حروف hex (صغيرة) من SHA-256 للمفتاح العام؛ يُعاد حسابه دائماً عند التحقق.</param>
/// <param name="SubjectPublicKeyInfo">بايتات المفتاح العام.</param>
public sealed record TrustedKey(
    string KeyId,
    [property: SuppressMessage("Performance", "CA1819:Properties should not return arrays", Justification = "صيغة العقد في خطة م2.")]
    byte[] SubjectPublicKeyInfo);

/// <summary>سبب رفض الحزمة.</summary>
public enum PackRejectReason
{
    None,
    Malformed,
    UnknownKey,
    BadSignature,
    OlderVersion,
    UnsupportedFormat,
    AppTooOld,
}

/// <summary>نتيجة التحقق: <see cref="Pack"/> غير فارغة فقط إذا <see cref="Ok"/>.</summary>
public sealed record PackVerification(bool Ok, PackRejectReason Reason, KnowledgePack? Pack)
{
    internal static PackVerification Reject(PackRejectReason reason) => new(false, reason, null);

    internal static PackVerification Accept(KnowledgePack pack) => new(true, PackRejectReason.None, pack);
}

/// <summary>مصدر قائمة الإيقاف الحالية (يجمعها Task F من الحزمة والأعلام).</summary>
public interface ISuspensionSource
{
    Suspensions Current { get; }
}
