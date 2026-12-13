using NeuroFix.Cloud;
using NeuroFix.Composition;
using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

/// <summary>نقطة وصل بسيطة: مصدر البيانات الحالي والنافذة الرئيسية.</summary>
internal static class AppServices
{
    /// <summary>مصدر بيانات الواجهة: المحرك الحقيقي افتراضياً، أو التجريبي مع <c>--demo</c>.</summary>
    public static IAppDataSource Data { get; set; } = new DemoDataSource();

    /// <summary>
    /// موافقة مشاركة النتائج المجهولة (مطفأة افتراضياً، تُحفظ في %LocalAppData%\NeuroFix\cloud\consent.json).
    /// كائن واحد تقرؤه صفحة الإعدادات والمحرك معاً؛ بدونها لا يُرسل أي قياس.
    /// </summary>
    public static IConsentStore Consent { get; } = new FileConsentStore(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "NeuroFix",
        "cloud"));

    /// <summary>هل نعرض بيانات توضيحية (وضع <c>--demo</c>)؟</summary>
    public static bool IsDemo => Data is DemoDataSource;

    /// <summary>النافذة الرئيسية للتنقل البرمجي بين الشاشات.</summary>
    public static MainWindow? Window { get; set; }

    /// <summary>يختار مصدر البيانات حسب سطر الأوامر: <c>--demo</c> يُبقي المصدر التجريبي.</summary>
    public static void ConfigureFromCommandLine(IReadOnlyList<string> args)
    {
        var demo = args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
        Data = demo ? new DemoDataSource() : EngineDataSource.CreateDefault(Strings.TryGet, Consent);
    }

    /// <summary>نص «بيانات توضيحية» يُضاف للعناوين الفرعية في الوضع التجريبي فقط.</summary>
    public static string DemoSuffix => IsDemo ? " · " + Strings.Get("Common_DemoData") : string.Empty;
}
