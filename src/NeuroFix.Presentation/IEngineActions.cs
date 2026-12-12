namespace NeuroFix.Presentation;

/// <summary>
/// أفعال إضافية يقدّمها المصدر الحقيقي (المحرك) فقط: إعادة الفحص والتراجع عن خطة.
/// الواجهة تتحقق منها بـ <c>is IEngineActions</c>؛ المصدر التجريبي لا يقدّمها.
/// </summary>
public interface IEngineActions
{
    /// <summary>ينسى نتيجة آخر فحص، فيُجرى فحص جديد عند الطلب التالي.</summary>
    void InvalidateScan();

    /// <summary>يتراجع عن خطة منفّذة (الخطوات العادية فقط) من اللقطات المحفوظة في السجل.</summary>
    /// <returns>true إذا نجح التراجع عن كل ما أمكن التراجع عنه.</returns>
    Task<bool> UndoPlanAsync(string planId, CancellationToken ct);
}
