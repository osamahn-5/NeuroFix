using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Measurement;

namespace NeuroFix.Core.Contracts;

/// <summary>حالة الوصفة في دورة الاعتماد (السيرفر هو المرجع؛ العقد 5).</summary>
public enum RecipeStatus
{
    Proposed,
    InLab,
    LabPassed,
    Approved,
    Active,
    Suspended,
    Rejected,
    NeedsRetest,
}

/// <summary>ماذا نفعل إن لم يتحسن المقياس بعد تنفيذ الوصفة.</summary>
public enum RollbackPolicy
{
    Auto,
    Ask,
    None,
}

/// <summary>شرط واحد على حقل في دليل (نفس دلالة <see cref="Op"/> في محرك القواعد).</summary>
public sealed record RecipeCondition(string Field, Op Op, string? Value);

/// <summary>«يوجد دليل واحد من هذا النوع تتحقق فيه كل شروط <see cref="Where"/>».</summary>
public sealed record EvidenceMatch(string EvidenceKind, IReadOnlyList<RecipeCondition> Where);

/// <summary>تكرار الخطوة لكل دليل مطابق، بحد أقصى <see cref="Max"/>.</summary>
public sealed record RecipeForEach(string EvidenceKind, IReadOnlyList<RecipeCondition> Where, int Max);

/// <summary>خطوة وصفة: لبنة مسجّلة + معاملات (نص حرفي أو قالب يُملأ من الأدلة ثم يُفحص).</summary>
public sealed record RecipeStep(string BrickId, IReadOnlyDictionary<string, string> Args, RecipeForEach? ForEach);

/// <summary>المقياس الذي يثبت نجاح الوصفة والعتبة المطلوبة (0.05..0.50).</summary>
public sealed record RecipeVerify(string Metric, Direction Direction, double Threshold);

/// <summary>على أي أجهزة تنطبق الوصفة.</summary>
public sealed record RecipeApplicability(int MinWindowsBuild, int? MaxWindowsBuild, IReadOnlyList<string> Arch, IReadOnlyList<int> ExcludeBuilds);

/// <summary>
/// وصفة إصلاح كما يحتاجها الجهاز. النصوص العربية و<c>provenance</c> يتحقق منها المحلّل ولا تدخل هنا.
/// المستوى و«يحتاج مدير» يُحسبان من اللبنات ولا يُكتبان في الوصفة.
/// </summary>
public sealed record Recipe(
    string Id,
    int Version,
    IReadOnlyList<string> ProblemIds,
    IReadOnlyList<EvidenceMatch> Preconditions,
    IReadOnlyList<RecipeStep> Steps,
    RecipeVerify Verify,
    RollbackPolicy RollbackPolicy,
    RecipeApplicability Applicability,
    RecipeStatus Status,
    int? CanaryPercent);

/// <summary>معلومات الجهاز اللازمة لاختيار الوصفات (Canary فقط بموافقة و<see cref="InstallId"/>).</summary>
public sealed record DeviceContext(int WindowsBuild, string Arch, string? InstallId, bool CanaryEligible);

/// <summary>وصفة بعد تحويلها إلى خطة قابلة للتنفيذ.</summary>
public sealed record CompiledRecipe(Recipe Recipe, FixPlan Plan, FixLevel Level, bool RequiresAdmin);

/// <summary>النتيجة النهائية لتشغيل وصفة.</summary>
public enum RecipeOutcome
{
    Improved,
    NoChange,
    RolledBack,
    NeedsUserDecision,
    RollbackUnavailable,
    Failed,
    Rejected,
}

/// <summary>نتيجة تشغيل وصفة: التنفيذ والمقارنة قبل/بعد (إن وُجدت) ومفتاح السبب.</summary>
public sealed record RecipeRunResult(
    string RecipeId,
    int Version,
    string PlanId,
    RecipeOutcome Outcome,
    PlanResult Execution,
    Comparison? Comparison,
    string? ReasonKey);

/// <summary>ينفّذ خطط دفعة واحدة: المحلية عبر PlanExecutor لكل خطة، وخطوات المدير لكل الخطط في طلب رفع صلاحيات واحد.</summary>
public interface IRecipePlanExecutor
{
    /// <summary>النتائج بنفس ترتيب <paramref name="plans"/>.</summary>
    Task<IReadOnlyList<PlanResult>> ExecuteAsync(IReadOnlyList<FixPlan> plans, CancellationToken ct);

    Task<PlanResult> RollbackAsync(string planId, CancellationToken ct);
}
