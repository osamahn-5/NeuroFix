using Microsoft.Win32;

namespace NeuroFix.Lab.Scenarios;

/// <summary><c>recipe.perf.disable_startup_machine</c>: عناصر Run وهمية في HKLM (جهاز CI يعمل بصلاحيات مدير).</summary>
public sealed class StartupMachineScenario : StartupScenario
{
    public StartupMachineScenario()
        : base("recipe.perf.disable_startup_machine", () => Registry.LocalMachine)
    {
    }
}
