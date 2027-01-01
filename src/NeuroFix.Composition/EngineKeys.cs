using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;
using NeuroFix.Core.Recipes;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Repair.Fixes;

namespace NeuroFix.Composition;

/// <summary>
/// كل مفاتيح resw التي يستخدمها المحرك (الاختبارات تتحقق من وجودها في العربية والإنجليزية).
/// </summary>
public static class EngineKeys
{
    public const string ImpactLow = "Impact_Low";
    public const string ImpactMedium = "Impact_Medium";
    public const string ImpactHigh = "Impact_High";
    public const string ImpactCritical = "Impact_Critical";

    public const string CauseActionGeneric = "CauseAction_Generic";

    public const string CaptionCpuAvg = "Caption_CpuAvg";
    public const string CaptionMemoryOf = "Caption_MemoryOf";
    public const string CaptionDiskFree = "Caption_DiskFree";
    public const string CaptionBootLater = "Caption_BootLater";
    public const string CaptionMeasured = "Caption_Measured";
    public const string CaptionDryRun = "Caption_DryRun";
    public const string ResultPending = "Result_Pending";

    public const string IssueTemp = "Issue_Temp";
    public const string IssueStartup = "Issue_Startup";
    public const string IssuePowerSaver = "Issue_PowerSaver";

    public const string PlanTitle = "Plan_Engine_Title";
    public const string PlanSubtitle = "Plan_Engine_Subtitle";
    public const string PlanEmpty = "Plan_Engine_Empty";
    public const string PlanEmptySubtitle = "Plan_Engine_EmptySubtitle";

    public const string StepCleanTemp = "Step_CleanTemp";
    public const string StepCleanWindowsTemp = "Step_CleanWindowsTemp";
    public const string StepCleanUpdateCache = "Step_CleanUpdateCache";
    public const string StepDisableStartup = "Step_DisableStartup";
    public const string StepPowerBalanced = "Step_PowerBalanced";
    public const string StepPowerHigh = "Step_PowerHigh";
    public const string StepUnknown = "Step_Unknown";
    public const string StepPlanRejected = "Step_PlanRejected";
    public const string StepWithOutcome = "Step_WithOutcome";
    public const string StepDetailClean = "StepDetail_Clean";
    public const string StepDetailStartup = "StepDetail_DisableStartup";
    public const string StepDetailPower = "StepDetail_Power";
    public const string StepRestorePrint = "Step_RestorePrint";
    public const string StepRestoreAudio = "Step_RestoreAudio";
    public const string StepRestoreUpdate = "Step_RestoreUpdate";
    public const string StepRestoreTime = "Step_RestoreTime";
    public const string StepRestoreInstaller = "Step_RestoreInstaller";
    public const string StepResetUpdate = "Step_ResetUpdate";
    public const string StepDetailResetUpdate = "StepDetail_ResetUpdate";
    public const string StepClearPrintQueue = "Step_ClearPrintQueue";
    public const string StepResyncTime = "Step_ResyncTime";
    public const string StepDetailRestoreServices = "StepDetail_RestoreServices";
    public const string StepDetailClearPrintQueue = "StepDetail_ClearPrintQueue";
    public const string StepDetailResyncTime = "StepDetail_ResyncTime";

    public const string ResultOk = "Result_Engine_Ok";
    public const string ResultPartial = "Result_Engine_Partial";
    public const string ResultNone = "Result_Engine_None";
    public const string ResultAutoRolledBack = "Result_Engine_AutoRolledBack";
    public const string ResultNeedsDecision = "Result_Engine_NeedsDecision";
    public const string ResultRollbackNeedsAdmin = "Result_Engine_RollbackNeedsAdmin";
    public const string ResultSubtitle = "Result_Engine_Subtitle";
    public const string ResultDryTitle = "Result_Engine_DryTitle";
    public const string ResultDrySubtitle = "Result_Engine_DrySubtitle";
    public const string ResultNothingTitle = "Result_Engine_NothingTitle";
    public const string ResultNothingSubtitle = "Result_Engine_NothingSubtitle";
    public const string ResultFreeSpace = "Result_FreeSpace";
    public const string ResultUsedMemory = "Result_IdleMemory";

    public const string VerdictImproved = "Verdict_Improved";
    public const string VerdictNoChange = "Verdict_NoChange";
    public const string VerdictWorse = "Verdict_Worse";
    public const string VerdictInconclusive = "Verdict_Inconclusive";

    public const string OutcomeOk = "Outcome_Ok";
    public const string OutcomeRolledBack = "Outcome_RolledBack";
    public const string OutcomeRejected = "Outcome_Rejected";
    public const string OutcomeFailed = "Outcome_Failed";
    public const string OutcomeSkipped = "Outcome_Skipped";

    public const string MsgGeneric = "Msg_Generic";

    public const string MetricCpu = "Metric_Cpu";
    public const string MetricMemory = "Metric_Memory";
    public const string MetricDisk = "Metric_DiskC";
    public const string MetricBoot = "Metric_Boot";

    public const string ActionClean = "Action_Clean";
    public const string ActionDisable = "Action_Disable";
    public const string ActionChange = "Action_ChangeWithApproval";

    public const string UndoAdminLater = "Undo_AdminLater";

    /// <summary>مفاتيح الرسائل التي قد تظهر في السجل أو النتيجة (تُحوَّل بـ <see cref="EngineText.MessageResourceKey"/>).</summary>
    public static IReadOnlyList<string> MessageKeys { get; } =
    [
        PerformanceFixKeys.Cleaned,
        PerformanceFixKeys.StartupDisabled,
        PerformanceFixKeys.StartupRestored,
        PerformanceFixKeys.PowerPlanSet,
        PerformanceFixKeys.PowerPlanRestored,
        PerformanceFixKeys.TargetNotFound,
        PerformanceFixKeys.SnapshotInvalid,
        PerformanceFixKeys.UnsupportedState,
        PerformanceFixKeys.SystemError,
        ExecutionKeys.NotReversible,
        ExecutionKeys.Exception,
        ExecutionKeys.Cancelled,
        ExecutionKeys.SkippedAfterFailure,
        ExecutionKeys.RollbackFailed,
        ExecutionKeys.NothingToRollback,
        ExecutionKeys.SnapshotInvalid,
        FixErrorKeys.ParamUnknown,
        FixErrorKeys.ParamMissing,
        FixErrorKeys.ParamWrongType,
        FixErrorKeys.ParamNotAllowed,
        FixErrorKeys.ParamPattern,
        FixErrorKeys.ParamTooLong,
        FixErrorKeys.ParamForbiddenChars,
        FixErrorKeys.PlanEmpty,
        FixErrorKeys.PlanTooManySteps,
        FixErrorKeys.PlanUnknownBrick,
        SuspensionKeys.SuspendedBrick,
        RecipeKeys.PlanEmpty,
        RecipeKeys.PlanMismatch,
        RecipeKeys.DuplicatePlanId,
        RecipeKeys.MetricUnknown,
        RecipeKeys.DirectionMismatch,
        RecipeKeys.ThresholdInvalid,
        RecipeKeys.MetricFailed,
        RecipeKeys.ExecutorError,
        RecipeKeys.RollbackUnavailable,
        ElevationKeys.Cancelled,
        ElevationKeys.NoResponse,
        ElevationKeys.HelperMissing,
        ElevationKeys.LaunchFailed,
        ElevationKeys.BadResponse,
        "elevated.bad_request",
        "elevated.bad_path",
        "elevated.too_large",
        "elevated.not_admin_step",
        "elevated.audit_unavailable",
        .. RepairFixKeys.All,
    ];

    /// <summary>معرّفات قواعد الأداء التي لها نص «الإجراء» و«إن أصلحناه».</summary>
    public static IReadOnlyList<string> KnownRuleIds { get; } =
    [
        "perf.disk_full",
        "perf.startup_heavy",
        "perf.power_saver",
        "perf.memory_pressure",
        "perf.temp_large",
        "repair.print_service_down",
        "repair.print_queue_stuck",
        "repair.audio_service_down",
        "repair.update_services_down",
        "repair.time_service_down",
        "repair.clock_off",
        "repair.installer_service_down",
        "repair.bluetooth_service_down",
        "repair.update_failing",
    ];

    /// <summary>القواعد التي لا يوجد لها إصلاح تلقائي (فلا نص «إن أصلحناه»).</summary>
    public static IReadOnlyList<string> RulesWithoutFix { get; } = ["perf.memory_pressure", "repair.bluetooth_service_down"];

    public static string CauseActionKey(string ruleId)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        return "CauseAction_" + ruleId.Replace('.', '_');
    }

    public static string CauseIfFixedKey(string ruleId)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        return "CauseIfFixed_" + ruleId.Replace('.', '_');
    }

    /// <summary>كل المفاتيح الثابتة أعلاه + مفاتيح الرسائل + مفاتيح القواعد المعروفة.</summary>
    public static IReadOnlyList<string> All()
    {
        var keys = typeof(EngineKeys)
            .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
        keys.AddRange(MessageKeys.Select(EngineText.MessageResourceKey));
        foreach (var rule in KnownRuleIds)
        {
            keys.Add(CauseActionKey(rule));
            if (!RulesWithoutFix.Contains(rule))
            {
                keys.Add(CauseIfFixedKey(rule));
            }
        }

        return keys.Distinct(StringComparer.Ordinal).ToList();
    }
}
