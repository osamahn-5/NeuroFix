namespace NeuroFix.Presentation;

/// <summary>نبرة اللون المعروض (جيد/تحذير/خطر/محايد).</summary>
public enum Tone { Good, Warning, Danger, Neutral }

/// <summary>مستوى حساسية الإجراء: آمن، متوسط، حساس.</summary>
public enum LevelTone { Safe, Medium, Sensitive }

public sealed record HealthModel(int Score, string BandKey, Tone Tone, int Issues, int Critical, int SafeFixes, DateTimeOffset LastScan);

public sealed record CauseModel(string Title, double Confidence, string ImpactKey, Tone ImpactTone, LevelTone Level, string ActionText, string? IfFixedText);

public sealed record ChangeModel(string WhenText, string Text);

public sealed record MetricModel(string TitleKey, string ValueText, double Percent, Tone Tone, string Caption);

public sealed record IssueModel(LevelTone Level, string Text, string ActionKey);

public sealed record PlanStepModel(int Index, string Title, string Detail, LevelTone Level, bool RequiresAdmin);

public sealed record PlanModel(string Title, string Subtitle, LevelTone Level, IReadOnlyList<PlanStepModel> Steps, bool NeedsUac);

public sealed record ResultMetricModel(string TitleKey, string BeforeText, string? AfterText, bool Pending, string Caption);

public sealed record ResultStepModel(string Text, bool Reversible)
{
    /// <summary>هل نُفّذت الخطوة فعلاً؟ (المصدر التجريبي: نعم دائماً).</summary>
    public bool Succeeded { get; init; } = true;

    /// <summary>خطوة نُفّذت بصلاحيات مدير ويمكن التراجع عنها لاحقاً، لكن ليس من التطبيق في هذه المرحلة.</summary>
    public bool UndoNeedsAdmin { get; init; }
}

public sealed record LogRowModel(DateTimeOffset At, string Action, string Reason, string OutcomeKey, Tone OutcomeTone, bool CanUndo)
{
    /// <summary>معرّف الخطة في سجل التدقيق (للتراجع)؛ null في المصدر التجريبي.</summary>
    public string? PlanId { get; init; }

    /// <summary>خطوة نُفّذت بصلاحيات مدير: التراجع عنها من التطبيق غير متاح في هذه المرحلة.</summary>
    public bool UndoNeedsAdmin { get; init; }
}

public sealed record HomeModel(HealthModel Health, CauseModel? TopCause, string? TopCauseSectionKey, IReadOnlyList<ChangeModel> Changes);

public sealed record PerformanceModel(IReadOnlyList<MetricModel> Metrics, IReadOnlyList<CauseModel> Causes, IReadOnlyList<IssueModel> Issues, int SafeFixCount);

public sealed record ResultModel(string Title, string Subtitle, IReadOnlyList<ResultMetricModel> Metrics, IReadOnlyList<ResultStepModel> Steps)
{
    /// <summary>معرّف الخطة المنفّذة (للتراجع)؛ null في التجربة الجافة والمصدر التجريبي.</summary>
    public string? PlanId { get; init; }
}
