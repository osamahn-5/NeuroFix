namespace NeuroFix.Core.Recipes;

/// <summary>مفاتيح ثابتة لنتائج الوصفات (تُترجم في الواجهة؛ لا نص حر).</summary>
public static class RecipeKeys
{
    /// <summary>سبب الخطة المبنية من وصفة.</summary>
    public const string PlanReason = "engine.recipe";

    public const string PlanEmpty = "recipe.plan_empty";
    public const string PlanMismatch = "recipe.plan_mismatch";
    public const string DuplicatePlanId = "recipe.duplicate_plan_id";
    public const string MetricUnknown = "recipe.metric_unknown";
    public const string DirectionMismatch = "recipe.metric_direction_mismatch";
    public const string ThresholdInvalid = "recipe.threshold_invalid";
    public const string MetricFailed = "recipe.metric_failed";
    public const string ExecutionFailed = "recipe.execution_failed";
    public const string ExecutorError = "recipe.executor_error";
    public const string Improved = "recipe.improved";
    public const string NoChange = "recipe.no_change";
    public const string Inconclusive = "recipe.inconclusive";
    public const string WorseNotReversible = "recipe.worse_not_reversible";
    public const string NeedsUserDecision = "recipe.needs_user_decision";
    public const string RolledBack = "recipe.rolled_back";
    public const string RollbackUnavailable = "recipe.rollback_unavailable";
    public const string NothingToRollback = "recipe.nothing_to_rollback";
}
