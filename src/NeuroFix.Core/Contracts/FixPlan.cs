using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace NeuroFix.Core.Contracts;

/// <summary>خطوة واحدة في خطة إصلاح: معرّف لبنة + معاملاتها (غير موثوقة حتى تُفحص).</summary>
public sealed record FixStep(string BrickId, IReadOnlyDictionary<string, string> Args);

/// <summary>
/// خطة إصلاح (قد تأتي من الذكاء الاصطناعي أو من وصفة) — تُرفض كاملة إن فشلت أي خطوة في التحقق.
/// <see cref="RecipeId"/> معرّف الوصفة التي وُلدت منها الخطة (اختياري)؛ لا يُكتب في JSON إن كان null
/// حتى يبقى شكل الخطة القديم كما هو.
/// </summary>
public sealed record FixPlan(
    string Id,
    IReadOnlyList<FixStep> Steps,
    string ReasonKey,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RecipeId = null);

/// <summary>سجل اللبنات المعروفة؛ أي معرّف غير مسجّل لا يُنفَّذ أبداً.</summary>
public interface IFixRegistry
{
    bool TryGet(string id, [NotNullWhen(true)] out IFixBrick? brick);

    IReadOnlyCollection<IFixBrick> All { get; }
}
