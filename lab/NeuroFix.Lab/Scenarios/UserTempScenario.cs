using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Lab.Scenarios;

/// <summary>
/// <c>recipe.perf.clean_user_temp</c>: ملفات قديمة ≥ 1 GiB في %TEMP% للمستخدم (الجذر نفسه الذي تنظفه اللبنة)،
/// والحارس في %LOCALAPPDATA% خارج المجلد المؤقت.
/// </summary>
public sealed class UserTempScenario : TempFilesScenario
{
    public UserTempScenario()
        : base(
            "recipe.perf.clean_user_temp",
            PerformanceFixCatalog.ResolveUserTempRoot,
            () => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
    {
    }
}
