using System.Diagnostics.CodeAnalysis;

namespace NeuroFix.Core.Contracts;

/// <summary>خطوة واحدة في خطة إصلاح: معرّف لبنة + معاملاتها (غير موثوقة حتى تُفحص).</summary>
public sealed record FixStep(string BrickId, IReadOnlyDictionary<string, string> Args);

/// <summary>خطة إصلاح (قد تأتي من الذكاء الاصطناعي) — تُرفض كاملة إن فشلت أي خطوة في التحقق.</summary>
public sealed record FixPlan(string Id, IReadOnlyList<FixStep> Steps, string ReasonKey);

/// <summary>سجل اللبنات المعروفة؛ أي معرّف غير مسجّل لا يُنفَّذ أبداً.</summary>
public interface IFixRegistry
{
    bool TryGet(string id, [NotNullWhen(true)] out IFixBrick? brick);

    IReadOnlyCollection<IFixBrick> All { get; }
}
