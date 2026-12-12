using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.Resources;
// نستخدم نسخة Windows App SDK (تعمل في التطبيق غير المحزَّم) لا Windows.Globalization
using AppLanguages = Microsoft.Windows.Globalization.ApplicationLanguages;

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
            var first = AppLanguages.PrimaryLanguageOverride;
            if (string.IsNullOrEmpty(first))
            {
                var languages = AppLanguages.Languages;
                first = languages.Count > 0 ? languages[0] : "ar-SA";
            }

            return first.StartsWith("ar", StringComparison.OrdinalIgnoreCase)
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;
        }
    }
}
