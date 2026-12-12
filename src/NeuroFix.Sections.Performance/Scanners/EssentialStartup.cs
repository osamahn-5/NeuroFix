namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>قائمة صغيرة ثابتة لعناصر الإقلاع الأساسية؛ أي شيء خارجها يُعدّ «غير أساسي».</summary>
public static class EssentialStartup
{
    private static readonly HashSet<string> ExactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "SecurityHealth",
        "SecurityHealthSystray",
        "RtkAudUService",
        "RtkAudUService64",
        "Windows Defender",
        "WindowsDefender",
        "IgfxTray",
        "HotKeysCmds",
        "Persistence",
        "NvBackend",
        "AMDNoiseSuppression",
    };

    private static readonly string[] Prefixes = ["SecurityHealth", "RtkAud", "Windows Defender"];

    public static bool IsEssential(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (ExactNames.Contains(name))
        {
            return true;
        }

        foreach (var prefix in Prefixes)
        {
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
