
namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>يقرأ ملف القواعد المضمّن <c>performance.rules.json</c> (يحمّله محرك الترجيح لاحقاً).</summary>
public static class PerformanceRules
{
    public const string ResourceName = "performance.rules.json";

    public static string LoadJson()
    {
        var assembly = typeof(PerformanceRules).Assembly;
        using var stream = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Embedded rules resource is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
