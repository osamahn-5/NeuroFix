using Microsoft.Windows.ApplicationModel.Resources;
using Microsoft.UI.Xaml;
using Windows.Globalization;

namespace NeuroFix.Shell;

/// <summary>قراءة نصوص الواجهة من ملفات resw (العربية افتراضية).</summary>
internal static class Strings
{
    private static readonly ResourceLoader Loader = new();

    public static string Get(string key) => Loader.GetString(key);

    /// <summary>الاتجاه من اليمين لليسار عندما تبدأ لغة الواجهة بـ ar.</summary>
    public static FlowDirection Direction
    {
        get
        {
            var first = Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride;
            if (string.IsNullOrEmpty(first))
            {
                var languages = ApplicationLanguages.Languages;
                first = languages.Count > 0 ? languages[0] : "ar-SA";
            }

            return first.StartsWith("ar", StringComparison.OrdinalIgnoreCase)
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;
        }
    }
}
