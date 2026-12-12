namespace NeuroFix.Sections.Performance.Fixes;

/// <summary>معرّفات لبنات قسم الأداء (ثابتة؛ تشير إليها القواعد والخطط).</summary>
public static class PerformanceBrickIds
{
    public const string CleanTemp = "perf.clean_temp";
    public const string CleanSystemTemp = "perf.clean_system_temp";
    public const string DisableStartup = "perf.disable_startup";
    public const string DisableStartupMachine = "perf.disable_startup_machine";
    public const string SetPowerPlan = "perf.set_power_plan";
}

/// <summary>مفاتيح رسائل نتائج اللبنات (تُترجم في الواجهة).</summary>
public static class PerformanceFixKeys
{
    public const string Cleaned = "fix.perf.cleaned";
    public const string StartupDisabled = "fix.perf.startup_disabled";
    public const string StartupRestored = "fix.perf.startup_restored";
    public const string PowerPlanSet = "fix.perf.power_plan_set";
    public const string PowerPlanRestored = "fix.perf.power_plan_restored";

    /// <summary>عملية لا يمكن التراجع عنها (مثل حذف الملفات المؤقتة).</summary>
    public const string NotReversible = "fix.not_reversible";

    /// <summary>العنصر المطلوب غير موجود؛ لم يتغير شيء.</summary>
    public const string TargetNotFound = "fix.target_not_found";

    /// <summary>اللقطة تالفة أو لا تخص هذه اللبنة؛ لم يتغير شيء.</summary>
    public const string SnapshotInvalid = "fix.snapshot_invalid";

    /// <summary>الحالة الحالية بصيغة غير متوقعة فلا يمكن ضمان التراجع؛ لم يتغير شيء.</summary>
    public const string UnsupportedState = "fix.unsupported_state";

    /// <summary>فشل الوصول إلى النظام (صلاحيات، أو واجهة النظام أعادت خطأ).</summary>
    public const string SystemError = "fix.system_error";
}
