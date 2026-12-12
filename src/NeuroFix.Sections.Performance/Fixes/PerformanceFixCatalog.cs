using Microsoft.Win32;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Fixes;

/// <summary>
/// المصنع الإنتاجي للبنات الأداء بجذورها الحقيقية. كل المسارات من واجهات النظام (لا من مدخلات المستخدم أو الذكاء الاصطناعي).
/// <see cref="CreateUserBricks"/> للعملية العادية، و<see cref="CreateAdminBricks"/> للمساعد بصلاحيات مدير فقط.
/// </summary>
public static class PerformanceFixCatalog
{
    public static IReadOnlyList<IFixBrick> CreateUserBricks(TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var deleter = new SafeDeleter(time);
        return
        [
            new TempCleanBrick(
                PerformanceBrickIds.CleanTemp,
                requiresAdmin: false,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["user"] = ResolveUserTempRoot() },
                deleter,
                time),
            new StartupDisableBrick(
                PerformanceBrickIds.DisableStartup,
                requiresAdmin: false,
                Registry.CurrentUser,
                StartupDisableBrick.DefaultBasePath,
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                time),
            new PowerPlanBrick(new PowerSchemeApi(), time),
        ];
    }

    public static IReadOnlyList<IFixBrick> CreateAdminBricks(TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        var deleter = new SafeDeleter(time);

        // مجلد ويندوز من واجهة المجلدات المعروفة، لا من متغير البيئة %WINDIR% (قد يُعبث به).
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return
        [
            new TempCleanBrick(
                PerformanceBrickIds.CleanSystemTemp,
                requiresAdmin: true,
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["windows_temp"] = Path.Combine(windows, "Temp"),
                    ["update_cache"] = Path.Combine(windows, "SoftwareDistribution", "Download"),
                },
                deleter,
                time),
            new StartupDisableBrick(
                PerformanceBrickIds.DisableStartupMachine,
                requiresAdmin: true,
                Registry.LocalMachine,
                StartupDisableBrick.DefaultBasePath,
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                time),
        ];
    }

    public static IReadOnlyList<IFixBrick> CreateAll(TimeProvider? time = null) =>
        [.. CreateUserBricks(time), .. CreateAdminBricks(time)];

    /// <summary>
    /// مجلد %TEMP% للمستخدم، بشرط أن يبدو فعلاً مجلداً مؤقتاً (اسمه Temp أو Tmp).
    /// لو كان متغير TEMP مضبوطاً خطأً على مجلد مهم (مثل مجلد المستخدم) نرجع إلى %LOCALAPPDATA%\Temp.
    /// </summary>
    public static string ResolveUserTempRoot()
    {
        var temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
        if (IsPlausibleTempRoot(temp))
        {
            return temp;
        }

        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return local.Length == 0 ? string.Empty : Path.Combine(local, "Temp");
    }

    public static bool IsPlausibleTempRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
        {
            return false;
        }

        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.Equals(name, "Temp", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "Tmp", StringComparison.OrdinalIgnoreCase);
    }
}
