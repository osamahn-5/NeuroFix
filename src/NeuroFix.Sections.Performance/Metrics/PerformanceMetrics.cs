using System.Globalization;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Sections.Performance.Metrics;

/// <summary>مفاتيح مقاييس الأداء (العقد 2). كلها «الأقل أفضل».</summary>
public static class PerformanceMetricKeys
{
    public const string TempUserMb = "temp.user_mb";
    public const string TempSystemMb = "temp.system_mb";
    public const string StartupEnabledCount = "startup.enabled_count";
    public const string PowerSaverActive = "power.saver_active";
    public const string UnitMb = "unit.mb";
    public const string UnitCount = "unit.count";
    public const string UnitFlag = "unit.flag";
}

/// <summary>ينشئ مقاييس الأداء الأربعة بجذور النظام الحقيقية.</summary>
public static class PerformanceMetrics
{
    public static IReadOnlyList<IMetricSampler> CreateAll() =>
    [
        new TempSizeSampler(
            PerformanceMetricKeys.TempUserMb,
            ["user_temp"],
            new TempSizeScanner(Folders("user_temp"), TimeProvider.System)),
        new TempSizeSampler(
            PerformanceMetricKeys.TempSystemMb,
            ["windows_temp", "update_cache"],
            new TempSizeScanner(Folders("windows_temp", "update_cache"), TimeProvider.System)),
        new StartupCountSampler(new StartupScanner(new SystemStartupSource(), TimeProvider.System)),
        new PowerSaverSampler(new PowerPlanScanner(new SystemPowerSchemeProvider(), TimeProvider.System)),
    ];

    // كل مقياس يقيس مجلداته فقط (لا مسح لمجلدات لا يحتاجها).
    private static List<TempFolder> Folders(params string[] scopes) =>
        TempSizeScanner.DefaultFolders().Where(f => scopes.Contains(f.Scope)).ToList();

    internal static bool IsTrue(Evidence e, string field) =>
        e.Data.TryGetValue(field, out var v) && string.Equals(v, "true", StringComparison.Ordinal);

    internal static long ReadLong(Evidence e, string field) =>
        e.Data.TryGetValue(field, out var v)
        && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
            ? n
            : throw new InvalidOperationException("Evidence field is missing or not a number: " + field);
}
