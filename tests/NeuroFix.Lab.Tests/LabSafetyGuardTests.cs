using NeuroFix.Lab;

namespace NeuroFix.Lab.Tests;

public class LabSafetyGuardTests
{
    private static readonly string[] GoodArgs = ["run", "--disposable-runner", "--image", "windows-2025"];

    private static Dictionary<string, string?> GoodEnv() => new(StringComparer.Ordinal)
    {
        ["GITHUB_ACTIONS"] = "true",
        ["CI"] = "true",
        ["RUNNER_ENVIRONMENT"] = "github-hosted",
        ["ImageOS"] = "win25",
    };

    [Fact]
    public void Guard_accepts_github_hosted_windows_runner_with_flag()
    {
        Assert.True(LabSafetyGuard.IsDisposableRunner(GoodEnv(), GoodArgs));
    }

    [Theory]
    [InlineData("GITHUB_ACTIONS")]
    [InlineData("CI")]
    [InlineData("RUNNER_ENVIRONMENT")]
    [InlineData("ImageOS")]
    public void Guard_refuses_outside_github_hosted_runner(string missing)
    {
        // كل متغير ناقص على حدة.
        var env = GoodEnv();
        env.Remove(missing);
        Assert.False(LabSafetyGuard.IsDisposableRunner(env, GoodArgs));

        // أو موجود بقيمة فارغة.
        env[missing] = null;
        Assert.False(LabSafetyGuard.IsDisposableRunner(env, GoodArgs));
    }

    [Theory]
    [InlineData("RUNNER_ENVIRONMENT", "self-hosted")]
    [InlineData("RUNNER_ENVIRONMENT", "GitHub-Hosted")]
    [InlineData("RUNNER_ENVIRONMENT", " github-hosted")]
    [InlineData("GITHUB_ACTIONS", "false")]
    [InlineData("GITHUB_ACTIONS", "TRUE")]
    [InlineData("CI", "1")]
    [InlineData("ImageOS", "ubuntu24")]
    [InlineData("ImageOS", "macos15")]
    public void Guard_refuses_wrong_values(string name, string value)
    {
        var env = GoodEnv();
        env[name] = value;
        Assert.False(LabSafetyGuard.IsDisposableRunner(env, GoodArgs));
    }

    [Fact]
    public void Guard_refuses_without_disposable_runner_flag()
    {
        Assert.False(LabSafetyGuard.IsDisposableRunner(GoodEnv(), ["run", "--image", "windows-2025"]));
        Assert.False(LabSafetyGuard.IsDisposableRunner(GoodEnv(), ["run", "--disposable-runner=yes"]));
        Assert.False(LabSafetyGuard.IsDisposableRunner(GoodEnv(), []));
    }

    [Fact]
    public void Guard_refuses_developer_machine_double_click()
    {
        // نقر مزدوج على جهاز المطوّر: لا متغيرات CI ولا وسائط.
        Assert.False(LabSafetyGuard.IsDisposableRunner(new Dictionary<string, string?>(), []));
        Assert.Equal(3, LabSafetyGuard.RefusedExitCode);
        Assert.Contains("رُفض التشغيل", LabSafetyGuard.RefusalMessageAr, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("windows-2022", "win22", true)]
    [InlineData("windows-2025", "win25", true)]
    [InlineData("windows-2025", "win25-vs2026", true)]
    [InlineData("windows-2022", "win25-vs2026", false)]
    [InlineData("windows-2025", "win250", false)]
    [InlineData("windows-2022", "win25", false)]
    [InlineData("windows-2025", null, false)]
    [InlineData("windows-2019", "win19", false)]
    public void Image_must_match_runner_image(string image, string? imageOs, bool expected)
    {
        Assert.Equal(expected, LabSafetyGuard.ImageMatches(image, imageOs));
    }
}
