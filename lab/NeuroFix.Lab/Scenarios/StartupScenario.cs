using Microsoft.Win32;

namespace NeuroFix.Lab.Scenarios;

/// <summary>
/// أساس سيناريوهي الإقلاع: ثلاث قيم Run وهمية بأسماء ثابتة تشير إلى notepad.exe (لا تُشغَّل أبداً: لا إعادة تشغيل ولا تسجيل دخول)،
/// وعنصر «أساسي» حارس يجب أن يبقى مفعّلاً. حالة التفعيل تُقرأ من <c>Explorer\StartupApproved\Run</c> كما يفعل ويندوز.
/// </summary>
public abstract class StartupScenario : ILabScenario
{
    internal const string RunPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal const string ApprovedPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    internal const string Command = @"%WINDIR%\System32\notepad.exe";

    /// <summary>يبدأ بـ SecurityHealth فيعدّه <c>EssentialStartup</c> أساسياً: الوصفة يجب ألا تلمسه.</summary>
    internal const string EssentialSentinel = "SecurityHealthNeuroFixLab";

    internal static readonly string[] FakeNames = ["NeuroFixLabStartupA", "NeuroFixLabStartupB", "NeuroFixLabStartupC"];

    private readonly Func<RegistryKey> _hive;

    protected StartupScenario(string recipeId, Func<RegistryKey> hive)
    {
        RecipeId = recipeId;
        _hive = hive;
    }

    public string RecipeId { get; }

    private static IEnumerable<string> AllNames => FakeNames.Append(EssentialSentinel);

    public Task InjectAsync(CancellationToken ct)
    {
        var hive = _hive();
        using (var run = hive.CreateSubKey(RunPath, writable: true))
        {
            foreach (var name in AllNames)
            {
                run.SetValue(name, Command, RegistryValueKind.ExpandString);
            }
        }

        // حالة ابتدائية نظيفة: لا قيمة «معطّل» قديمة لهذه الأسماء.
        DeleteApproved(hive);

        if (!AllNames.All(n => IsEnabled(hive, n)))
        {
            throw new InvalidOperationException("lab.inject_unsupported");
        }

        return Task.CompletedTask;
    }

    public Task<bool> VerifyFixedAsync(CancellationToken ct)
    {
        var hive = _hive();
        return Task.FromResult(FakeNames.All(n => !IsEnabled(hive, n)));
    }

    public Task<bool> VerifyRolledBackAsync(CancellationToken ct)
    {
        var hive = _hive();
        return Task.FromResult(FakeNames.All(n => IsEnabled(hive, n)));
    }

    /// <summary>الحارس الأساسي ما زال مفعّلاً، وقيم Run (الأوامر) ما زالت كما هي: اللبنة تعطّل ولا تحذف.</summary>
    public Task<bool> SideEffectsCleanAsync(CancellationToken ct)
    {
        var hive = _hive();
        using var run = hive.OpenSubKey(RunPath, writable: false);
        var commandsIntact = run is not null
            && AllNames.All(n => string.Equals(
                run.GetValue(n, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
                Command,
                StringComparison.Ordinal));
        return Task.FromResult(commandsIntact && IsEnabled(hive, EssentialSentinel));
    }

    public Task CleanupAsync(CancellationToken ct)
    {
        var hive = _hive();
        using (var run = hive.OpenSubKey(RunPath, writable: true))
        {
            foreach (var name in AllNames)
            {
                run?.DeleteValue(name, throwOnMissingValue: false);
            }
        }

        DeleteApproved(hive);
        return Task.CompletedTask;
    }

    private static void DeleteApproved(RegistryKey hive)
    {
        using var approved = hive.OpenSubKey(ApprovedPath, writable: true);
        foreach (var name in AllNames)
        {
            approved?.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    /// <summary>البايت الأول الفردي في StartupApproved يعني «معطّل»؛ غياب القيمة = مفعّل.</summary>
    private static bool IsEnabled(RegistryKey hive, string name)
    {
        using var approved = hive.OpenSubKey(ApprovedPath, writable: false);
        return approved?.GetValue(name) is not byte[] { Length: > 0 } data || (data[0] & 1) == 0;
    }
}
