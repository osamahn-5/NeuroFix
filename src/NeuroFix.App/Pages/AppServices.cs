using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

/// <summary>نقطة وصل بسيطة: مصدر البيانات الحالي والنافذة الرئيسية. يستبدل Task 7 المصدر التجريبي.</summary>
internal static class AppServices
{
    /// <summary>مصدر بيانات الواجهة (تجريبي حتى يربط Task 7 المحرك الحقيقي).</summary>
    public static IAppDataSource Data { get; set; } = new DemoDataSource();

    /// <summary>النافذة الرئيسية للتنقل البرمجي بين الشاشات.</summary>
    public static MainWindow? Window { get; set; }
}
