namespace NeuroFix.Lab.Scenarios;

/// <summary>
/// <c>recipe.perf.clean_system_temp</c>: ملفات قديمة ≥ 1 GiB في Windows\Temp (يحتاج صلاحيات مدير، وجهاز CI يعمل بها)،
/// والحارس في ProgramData خارج مجلدات النظام المؤقتة.
/// </summary>
public sealed class SystemTempScenario : TempFilesScenario
{
    public SystemTempScenario()
        : base(
            "recipe.perf.clean_system_temp",
            () => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"),
            () => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData))
    {
    }
}
