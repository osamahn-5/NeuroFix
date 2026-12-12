using System.Collections.ObjectModel;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Fixes;

/// <summary>
/// نتيجة فحص خطة. عند الرفض: <see cref="StepIndex"/> يشير إلى الخطوة المخالفة (إن وُجدت)،
/// و<see cref="Level"/> = Safe و<see cref="RequiresAdmin"/> = false.
/// </summary>
public sealed record PlanValidation(bool IsValid, string? ErrorKey, int? StepIndex, FixLevel Level, bool RequiresAdmin);

/// <summary>
/// يفحص خطة إصلاح كاملة قبل تنفيذ أي خطوة. أي خطوة مخالفة ترفض الخطة كلها.
/// </summary>
public static class FixPlanValidator
{
    public const int MaxSteps = 20;

    public static PlanValidation Validate(FixPlan plan, IFixRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(registry);

        var steps = plan.Steps;
        if (steps is null || steps.Count == 0)
        {
            return Reject(FixErrorKeys.PlanEmpty, null);
        }

        if (steps.Count > MaxSteps)
        {
            return Reject(FixErrorKeys.PlanTooManySteps, null);
        }

        var level = FixLevel.Safe;
        var requiresAdmin = false;

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step is null || step.BrickId is null || !registry.TryGet(step.BrickId, out var brick))
            {
                return Reject(FixErrorKeys.PlanUnknownBrick, i);
            }

            var args = step.Args ?? ReadOnlyDictionary<string, string>.Empty;
            var result = FixParameterValidator.Validate(brick.Parameters, args);
            if (!result.IsValid)
            {
                return Reject(result.ErrorKey ?? FixErrorKeys.ParamWrongType, i);
            }

            if (brick.Level > level)
            {
                level = brick.Level;
            }

            requiresAdmin |= brick.RequiresAdmin;
        }

        return new PlanValidation(true, null, null, level, requiresAdmin);
    }

    private static PlanValidation Reject(string errorKey, int? stepIndex) =>
        new(false, errorKey, stepIndex, FixLevel.Safe, false);
}
