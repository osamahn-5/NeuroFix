namespace NeuroFix.Core.Knowledge;

/// <summary>المفاتيح العامة الموثوقة لتوقيع حزم المعرفة. المفتاح الخاص لا يدخل المستودع أبداً.</summary>
public static class TrustedKeys
{
    // يضيف المطوّر مفتاحه العام هنا بعد `PackSigner keygen` (تطبع الأداة سطر C# جاهزاً للصق).
    // قائمة فارغة = لا تُقبل أي حزمة من السحابة، ويعمل التطبيق بالحزمة المضمّنة فقط.
    public static IReadOnlyList<TrustedKey> All { get; } = [];
}
