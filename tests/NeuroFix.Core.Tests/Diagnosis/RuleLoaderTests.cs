using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;

namespace NeuroFix.Core.Tests.Diagnosis;

public class RuleLoaderTests
{
    private const string Good = """
        {"id":"perf.disk_full","section":"performance","titleKey":"diag.disk","impact":"high","minScore":0.6,
         "conditions":[{"evidenceKind":"disk.volume","field":"usedPercent","op":"gte","value":"90","weight":0.7},
                       {"evidenceKind":"disk.volume","field":"isSystem","op":"eq","value":true,"weight":0.3}],
         "suggestedBrickIds":["perf.clean_temp"]}
        """;

    [Fact]
    public void Valid_rule_is_loaded_with_all_fields()
    {
        var rules = RuleLoader.Load("{\"rules\":[" + Good + "]}");

        var rule = Assert.Single(rules);
        Assert.Equal("perf.disk_full", rule.Id);
        Assert.Equal(SectionId.Performance, rule.Section);
        Assert.Equal(Severity.High, rule.Impact);
        Assert.Equal(0.6, rule.MinScore);
        Assert.Equal(2, rule.Conditions.Count);
        Assert.Equal(Op.Gte, rule.Conditions[0].Op);
        Assert.Equal("true", rule.Conditions[1].Value);
        Assert.Equal(["perf.clean_temp"], rule.SuggestedBrickIds);
    }

    [Fact]
    public void Broken_rule_skipped_others_loaded()
    {
        var json = "{\"rules\":["
            + "{\"id\":\"noconds\",\"section\":\"performance\",\"titleKey\":\"t\",\"impact\":\"low\",\"minScore\":0.5,\"conditions\":[]},"
            + "{\"id\":\"badenum\",\"section\":\"nowhere\",\"titleKey\":\"t\",\"impact\":\"low\",\"minScore\":0.5,\"conditions\":[{\"evidenceKind\":\"k\",\"field\":\"f\",\"op\":\"exists\",\"weight\":1}]},"
            + "{\"id\":\"badweight\",\"section\":\"performance\",\"titleKey\":\"t\",\"impact\":\"low\",\"minScore\":0.5,\"conditions\":[{\"evidenceKind\":\"k\",\"field\":\"f\",\"op\":\"exists\",\"weight\":7}]},"
            + "{\"id\":\"novalue\",\"section\":\"performance\",\"titleKey\":\"t\",\"impact\":\"low\",\"minScore\":0.5,\"conditions\":[{\"evidenceKind\":\"k\",\"field\":\"f\",\"op\":\"gt\",\"weight\":1}]},"
            + "42,"
            + Good + "]}";

        var rules = RuleLoader.Load(json);

        Assert.Equal(["perf.disk_full"], rules.Select(r => r.Id));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"rules\":")]
    [InlineData("[]")]
    [InlineData("{\"rules\":5}")]
    [InlineData("null")]
    public void Malformed_json_returns_empty(string json)
    {
        Assert.Empty(RuleLoader.Load(json));
    }

    [Fact]
    public void Root_array_and_pascal_case_enums_accepted()
    {
        var json = "[" + Good.Replace("\"performance\"", "\"Performance\"", StringComparison.Ordinal)
            .Replace("\"high\"", "\"High\"", StringComparison.Ordinal)
            .Replace("\"gte\"", "\"Gte\"", StringComparison.Ordinal) + "]";

        var rule = Assert.Single(RuleLoader.Load(json));

        Assert.Equal(Severity.High, rule.Impact);
        Assert.Equal(Op.Gte, rule.Conditions[0].Op);
    }

    [Fact]
    public void Duplicate_ids_keep_first()
    {
        var rules = RuleLoader.Load("{\"rules\":[" + Good + "," + Good.Replace("0.6", "0.9", StringComparison.Ordinal) + "]}");

        Assert.Equal(0.6, Assert.Single(rules).MinScore);
    }
}
