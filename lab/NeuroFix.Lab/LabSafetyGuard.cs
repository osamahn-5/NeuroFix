namespace NeuroFix.Lab;

/// <summary>
/// حارس الأمان الأول للمختبر: المختبر يحقن أعطالاً حقيقية (يحذف ملفات، ويعدّل السجل، ويغيّر خطة الطاقة)،
/// لذلك لا يعمل إلا على جهاز GitHub مؤقت يُمحى بعد انتهاء الوظيفة.
/// يُستدعى قبل إنشاء أي سيناريو أو لمس أي شيء؛ أي شرط ناقص = رفض.
/// </summary>
public static class LabSafetyGuard
{
    /// <summary>الوسيط الصريح الذي يؤكد أن المستدعي يعرف أن الجهاز مؤقت.</summary>
    public const string DisposableRunnerArg = "--disposable-runner";

    /// <summary>رمز الخروج عند الرفض.</summary>
    public const int RefusedExitCode = 3;

    /// <summary>رسالة الرفض بالفصحى.</summary>
    public const string RefusalMessageAr =
        "رُفض التشغيل: مختبر نورو فيكس يحقن أعطالاً حقيقية في الجهاز، ولا يعمل إلا على جهاز GitHub مؤقت " +
        "(GITHUB_ACTIONS=true و CI=true و RUNNER_ENVIRONMENT=github-hosted وصورة ويندوز) مع الوسيط --disposable-runner. " +
        "لم يُلمس أي شيء في هذا الجهاز.";

    /// <summary>
    /// true فقط إذا اجتمعت كل الشروط: <c>GITHUB_ACTIONS=true</c>، <c>CI=true</c>،
    /// <c>RUNNER_ENVIRONMENT=github-hosted</c> (يستبعد الأجهزة ذاتية الاستضافة)، <c>ImageOS</c> يبدأ بـ <c>win</c>،
    /// والوسيط <c>--disposable-runner</c>. المقارنات حرفية (لا تجاهل لحالة الأحرف ولا مسافات زائدة).
    /// </summary>
    public static bool IsDisposableRunner(IReadOnlyDictionary<string, string?> env, IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(args);

        return Is(env, "GITHUB_ACTIONS", "true")
            && Is(env, "CI", "true")
            && Is(env, "RUNNER_ENVIRONMENT", "github-hosted")
            && env.TryGetValue("ImageOS", out var imageOs)
            && imageOs is not null
            && imageOs.StartsWith("win", StringComparison.Ordinal)
            && args.Any(a => string.Equals(a, DisposableRunnerArg, StringComparison.Ordinal));
    }

    /// <summary>يقرأ متغيرات البيئة الحقيقية اللازمة للحارس فقط.</summary>
    public static IReadOnlyDictionary<string, string?> ReadEnvironment()
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var name in (string[])["GITHUB_ACTIONS", "CI", "RUNNER_ENVIRONMENT", "ImageOS"])
        {
            map[name] = Environment.GetEnvironmentVariable(name);
        }

        return map;
    }

    /// <summary>
    /// يتأكد أن اسم الصورة المطلوب يطابق صورة الجهاز الفعلية: windows-2022 ↔ <c>win22</c>، وwindows-2025 ↔ <c>win25</c>
    /// (أو متغيراتها مثل <c>win25-vs2026</c>).
    /// </summary>
    public static bool ImageMatches(string image, string? imageOs)
    {
        var expected = image switch
        {
            "windows-2022" => "win22",
            "windows-2025" => "win25",
            _ => null,
        };
        return expected is not null && imageOs is not null
            && (string.Equals(imageOs, expected, StringComparison.Ordinal)
                || imageOs.StartsWith(expected + "-", StringComparison.Ordinal));
    }

    private static bool Is(IReadOnlyDictionary<string, string?> env, string name, string expected) =>
        env.TryGetValue(name, out var value) && string.Equals(value, expected, StringComparison.Ordinal);
}
