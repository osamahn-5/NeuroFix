using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Lab;

namespace NeuroFix.Lab.Tests;

public class LabResultTests
{
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    private static readonly string[] TopKeys = ["format", "image", "appCommit", "results"];
    private static readonly string[] ResultKeys =
        ["recipeId", "version", "definition", "definitionSha256", "computed", "checks", "metric", "durationMs", "failureKey"];
    private static readonly string[] ComputedKeys = ["level", "requiresAdmin", "brickIds"];
    private static readonly string[] CheckKeys = ["detect", "apply", "verify", "rollback", "sideEffects"];
    private static readonly string[] MetricKeys = ["key", "before", "after", "verdict"];
    private static readonly string[] CheckValues = ["pass", "fail", "not_reversible"];

    private static string[] Keys(JsonElement e) => [.. e.EnumerateObject().Select(p => p.Name)];

    [Fact]
    public void Result_json_matches_contract_3_and_has_no_free_text()
    {
        var failed = TestData.Result(LabCheck.Fail, "NoChange") with { FailureKey = LabFailureKeys.RollbackFailed };
        var doc = new LabResultDocument(1, "windows-2022", Commit, [TestData.Result(LabCheck.NotReversible, "Improved"), failed]);
        using var json = JsonDocument.Parse(LabResultWriter.Serialize(doc));
        var root = json.RootElement;

        Assert.Equal(TopKeys, Keys(root));
        Assert.Equal(1, root.GetProperty("format").GetInt32());
        Assert.Equal("windows-2022", root.GetProperty("image").GetString());
        Assert.Equal(Commit, root.GetProperty("appCommit").GetString());
        Assert.Equal(2, root.GetProperty("results").GetArrayLength());

        foreach (var r in root.GetProperty("results").EnumerateArray())
        {
            Assert.Equal(ResultKeys, Keys(r));
            Assert.Equal(ComputedKeys, Keys(r.GetProperty("computed")));
            Assert.Equal(CheckKeys, Keys(r.GetProperty("checks")));
            Assert.Equal(MetricKeys, Keys(r.GetProperty("metric")));
            Assert.All(r.GetProperty("checks").EnumerateObject(), c => Assert.Contains(c.Value.GetString()!, CheckValues));
            Assert.Equal(JsonValueKind.Number, r.GetProperty("metric").GetProperty("before").ValueKind);
            Assert.Equal(JsonValueKind.Number, r.GetProperty("durationMs").ValueKind);
            var failure = r.GetProperty("failureKey");
            Assert.True(failure.ValueKind == JsonValueKind.Null
                || System.Text.RegularExpressions.Regex.IsMatch(failure.GetString()!, "\\Alab\\.[a-z_]{1,60}\\z"));
        }

        Assert.Equal(JsonValueKind.Null, root.GetProperty("results")[0].GetProperty("failureKey").ValueKind);
    }

    [Theory]
    [InlineData("lab.Some free text")]
    [InlineData("فشل التنظيف")]
    [InlineData("other.key")]
    public void Free_text_failure_key_is_refused(string key)
    {
        var doc = new LabResultDocument(1, "windows-2025", Commit, [TestData.Result(LabCheck.Pass, "Improved") with { FailureKey = key }]);
        Assert.Throws<InvalidOperationException>(() => LabResultWriter.Serialize(doc));
    }

    [Fact]
    public void Contract_limits_enforced()
    {
        var ok = TestData.Result(LabCheck.Pass, "Improved");
        Assert.Throws<InvalidOperationException>(() => LabResultWriter.Serialize(new LabResultDocument(1, "windows-2019", Commit, [ok])));
        Assert.Throws<InvalidOperationException>(() => LabResultWriter.Serialize(new LabResultDocument(1, "windows-2025", Commit.ToUpperInvariant(), [ok])));
        Assert.Throws<InvalidOperationException>(() => LabResultWriter.Serialize(new LabResultDocument(1, "windows-2025", Commit, [])));
        Assert.Throws<InvalidOperationException>(() => LabResultWriter.Serialize(
            new LabResultDocument(1, "windows-2025", Commit, [ok with { Definition = new string('x', 33 * 1024) }])));
        Assert.Throws<InvalidOperationException>(() => LabResultWriter.Serialize(
            new LabResultDocument(1, "windows-2025", Commit, [ok with { Metric = ok.Metric with { Verdict = "Great" } }])));
    }

    [Fact]
    public void Inconclusive_verdict_fails_lab()
    {
        Assert.True(LabVerdict.IsPassed(TestData.Result(LabCheck.Pass, "Improved"), RollbackPolicy.Auto));
        foreach (var verdict in (string[])["Inconclusive", "NoChange", "Worse"])
        {
            Assert.False(LabVerdict.IsPassed(TestData.Result(LabCheck.Pass, verdict), RollbackPolicy.Auto));
            Assert.False(LabVerdict.IsPassed(TestData.Result(LabCheck.NotReversible, verdict), RollbackPolicy.None));
        }
    }

    [Fact]
    public void Rollback_not_reversible_allowed_only_for_policy_none()
    {
        var notReversible = TestData.Result(LabCheck.NotReversible, "Improved");
        Assert.True(LabVerdict.IsPassed(notReversible, RollbackPolicy.None));
        Assert.False(LabVerdict.IsPassed(notReversible, RollbackPolicy.Auto));
        Assert.False(LabVerdict.IsPassed(notReversible, RollbackPolicy.Ask));
        Assert.False(LabVerdict.IsPassed(TestData.Result(LabCheck.Fail, "Improved"), RollbackPolicy.None));
    }

    [Fact]
    public void Any_failed_check_fails_lab()
    {
        var ok = TestData.Result(LabCheck.Pass, "Improved");
        Assert.False(LabVerdict.IsPassed(ok with { Checks = ok.Checks with { Detect = LabCheck.Fail } }, RollbackPolicy.Auto));
        Assert.False(LabVerdict.IsPassed(ok with { Checks = ok.Checks with { Apply = LabCheck.Fail } }, RollbackPolicy.Auto));
        Assert.False(LabVerdict.IsPassed(ok with { Checks = ok.Checks with { Verify = LabCheck.Fail } }, RollbackPolicy.Auto));
        Assert.False(LabVerdict.IsPassed(ok with { Checks = ok.Checks with { SideEffects = LabCheck.Fail } }, RollbackPolicy.Auto));
    }
}
