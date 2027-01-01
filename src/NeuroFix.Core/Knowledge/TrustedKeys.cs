namespace NeuroFix.Core.Knowledge;

/// <summary>المفاتيح العامة الموثوقة لتوقيع حزم المعرفة. المفتاح الخاص لا يدخل المستودع أبداً.</summary>
public static class TrustedKeys
{
    // يضيف المطوّر مفتاحه العام هنا بعد `PackSigner keygen` (تطبع الأداة سطر C# جاهزاً للصق).
    // قائمة فارغة = لا تُقبل أي حزمة من السحابة، ويعمل التطبيق بالحزمة المضمّنة فقط.
    public static IReadOnlyList<TrustedKey> All { get; } =
    [
        // ⚠️ مفتاح تطوير مؤقت (2027-01-01) بطلب صاحب المشروع. يُستبدل بمفتاح حقيقي يُولَّد على جهاز
        // المطوّر قبل الإطلاق العام، ويُحذف هذا السطر ومن TRUSTED_PUBLIC_KEYS في السيرفر.
        new TrustedKey("6571ec9a", Convert.FromBase64String("MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEoxL7UuqCFfNcf11ZJOhid9FYmPZE4HW6EjIidgzKqKZP/TG4/pMzbZKcRVnUo9UjsGgABWVQC+5z3wz/SIUAAA==")),
    ];
}
