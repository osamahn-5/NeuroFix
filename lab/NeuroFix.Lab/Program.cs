using System.Text;
using NeuroFix.Lab.Scenarios;

namespace NeuroFix.Lab;

/// <summary>
/// نقطة دخول المختبر:
/// <c>run --disposable-runner --image windows-2025 --out results.json [--recipes lab/recipes]</c> — يحقن الأعطال ويختبر الوصفات؛
/// <c>upload --in results.json --server https://…</c> — يرفع النتائج بهوية GitHub OIDC.
/// رموز الخروج: 0 كل الوصفات ناجحة/رُفعت، 1 وصفة فاشلة أو فشل الرفع، 2 وسائط خاطئة، 3 رفض الحارس.
/// </summary>
internal static class Program
{
    private const int ExitOk = 0;
    private const int ExitFailed = 1;
    private const int ExitBadArguments = 2;

    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var command = args.Length > 0 ? args[0] : string.Empty;
        return command switch
        {
            "run" => await RunAsync(args).ConfigureAwait(false),
            "upload" => await UploadAsync(args).ConfigureAwait(false),
            _ => Usage(),
        };
    }

    private static int Usage()
    {
        Console.Error.WriteLine("الاستعمال: NeuroFix.Lab run --disposable-runner --image <windows-2022|windows-2025> --out <file>");
        Console.Error.WriteLine("           NeuroFix.Lab upload --in <file> --server <https://…>");
        return ExitBadArguments;
    }

    private static async Task<int> RunAsync(string[] args)
    {
        // الحارس أولاً، قبل قراءة أي ملف أو إنشاء أي سيناريو أو لمس أي شيء.
        var env = LabSafetyGuard.ReadEnvironment();
        if (!LabSafetyGuard.IsDisposableRunner(env, args))
        {
            Console.Error.WriteLine(LabSafetyGuard.RefusalMessageAr);
            return LabSafetyGuard.RefusedExitCode;
        }

        var image = Option(args, "--image");
        var output = Option(args, "--out");
        var commit = Environment.GetEnvironmentVariable("GITHUB_SHA");
        if (image is null || output is null || !LabResultWriter.ImageShape().IsMatch(image)
            || !LabSafetyGuard.ImageMatches(image, env.GetValueOrDefault("ImageOS")))
        {
            Console.Error.WriteLine("وسائط خاطئة: --image يجب أن يكون windows-2022 أو windows-2025 ومطابقاً لصورة الجهاز (ImageOS="
                + env.GetValueOrDefault("ImageOS") + ")، و--out إلزامي.");
            return ExitBadArguments;
        }

        if (commit is null || commit.Length != 40 || !commit.All(Uri.IsHexDigit) || commit.Any(char.IsUpper))
        {
            Console.Error.WriteLine("وسائط خاطئة: GITHUB_SHA غير صالح.");
            return ExitBadArguments;
        }

        var recipesDir = Option(args, "--recipes") ?? Path.Combine(Environment.CurrentDirectory, "lab", "recipes");
        var files = LabRecipeLoader.LoadAll(recipesDir);
        var scenarios = LabScenarioCatalog.CreateAll();
        if (files.Count == 0
            || files.Count != scenarios.Count
            || files.Any(f => scenarios.Count(s => string.Equals(s.RecipeId, f.Recipe.Id, StringComparison.Ordinal)) != 1))
        {
            Console.Error.WriteLine("كل وصفة في lab/recipes تحتاج سيناريو واحداً بالضبط، والعكس.");
            return ExitFailed;
        }

        var runner = new LabRunner(RecipeLabEngine.CreateReal());
        var results = new List<LabRecipeResult>();
        var allPassed = true;
        foreach (var file in files)
        {
            var scenario = scenarios.Single(s => string.Equals(s.RecipeId, file.Recipe.Id, StringComparison.Ordinal));
            var result = await runner.RunAsync(file, scenario, CancellationToken.None).ConfigureAwait(false);
            var passed = LabVerdict.IsPassed(result, file.Recipe.RollbackPolicy);
            allPassed &= passed;
            results.Add(result);

            var c = result.Checks;
            Console.WriteLine(
                (passed ? "✔ نجحت " : "✘ فشلت ") + result.RecipeId
                + " | اكتشاف=" + c.Detect + " تنفيذ=" + c.Apply + " تحقق=" + c.Verify
                + " تراجع=" + c.Rollback + " آثار=" + c.SideEffects
                + " | " + result.Metric.Key + ": " + Fmt(result.Metric.Before) + " ← " + Fmt(result.Metric.After)
                + " (" + result.Metric.Verdict + ")"
                + (result.FailureKey is null ? string.Empty : " | " + result.FailureKey));
        }

        await LabResultWriter.WriteAsync(output, new LabResultDocument(1, image, commit, results), CancellationToken.None)
            .ConfigureAwait(false);
        Console.WriteLine(allPassed
            ? "اجتازت كل الوصفات المختبر على " + image + "."
            : "فشلت وصفة واحدة على الأقل على " + image + " (انحدار يمنع الدمج).");
        return allPassed ? ExitOk : ExitFailed;
    }

    private static async Task<int> UploadAsync(string[] args)
    {
        var input = Option(args, "--in");
        var server = Option(args, "--server");
        if (input is null || server is null || !Uri.TryCreate(server, UriKind.Absolute, out var serverUri))
        {
            return Usage();
        }

        var env = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            [LabUploader.RequestUrlVariable] = Environment.GetEnvironmentVariable(LabUploader.RequestUrlVariable),
            [LabUploader.RequestTokenVariable] = Environment.GetEnvironmentVariable(LabUploader.RequestTokenVariable),
        };

        var body = await File.ReadAllBytesAsync(input).ConfigureAwait(false);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var ok = await new LabUploader(http, Console.Out).UploadAsync(body, serverUri, env, CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine(ok ? "رُفعت نتائج المختبر." : "فشل رفع نتائج المختبر.");
        return ok ? ExitOk : ExitFailed;
    }

    private static string? Option(string[] args, string name)
    {
        for (var i = 1; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.Ordinal))
            {
                return args[i + 1];
            }
        }

        return null;
    }

    private static string Fmt(double value) => value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
}
