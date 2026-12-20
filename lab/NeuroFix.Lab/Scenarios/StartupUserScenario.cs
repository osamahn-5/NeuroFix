using Microsoft.Win32;

namespace NeuroFix.Lab.Scenarios;

/// <summary><c>recipe.perf.disable_startup_user</c>: عناصر Run وهمية في HKCU.</summary>
public sealed class StartupUserScenario : StartupScenario
{
    public StartupUserScenario()
        : base("recipe.perf.disable_startup_user", () => Registry.CurrentUser)
    {
    }
}
