using System.Globalization;

namespace NeuroFix.Sections.Performance.Scanners;

/// <summary>تنسيق الأرقام بثقافة ثابتة حتى تكون قيم الأدلة قابلة للقراءة آلياً دائماً.</summary>
internal static class Fmt
{
    public static string D(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    public static string L(long value) => value.ToString(CultureInfo.InvariantCulture);

    public static string B(bool value) => value ? "true" : "false";
}
