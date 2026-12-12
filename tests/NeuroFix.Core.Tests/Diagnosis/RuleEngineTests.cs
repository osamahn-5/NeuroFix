using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using static NeuroFix.Core.Tests.Diagnosis.DiagnosisTestHelpers;

namespace NeuroFix.Core.Tests.Diagnosis;

public class RuleEngineTests
{
    [Fact]
    public void Confidence_is_weighted_fraction()
    {
        var rule = Rule(
            "r",
            [Cond("k", "a", Op.Gte, "10", 0.6), Cond("k", "b", Op.Eq, "x", 0.2), Cond("m", "c", Op.Exists, null, 0.2)],
            minScore: 0.1);
        var ev = new[] { Ev("e1", "k", ("a", "12"), ("b", "y")) };

        var causes = RuleEngine.Evaluate(ev, [rule], Registry());

        var cause = Assert.Single(causes);
        Assert.Equal(0.6, cause.Confidence, 6);
        Assert.Equal(["e1"], cause.EvidenceIds);
    }

    [Fact]
    public void Below_min_score_not_reported()
    {
        var rule = Rule("r", [Cond("k", "a", Op.Gt, "10", 0.5), Cond("k", "b", Op.Gt, "10", 0.5)], minScore: 0.8);
        var ev = new[] { Ev("e1", "k", ("a", "50"), ("b", "1")) };

        Assert.Empty(RuleEngine.Evaluate(ev, [rule], Registry()));
    }

    [Fact]
    public void Exactly_min_score_is_reported()
    {
        var rule = Rule("r", [Cond("k", "a", Op.Gt, "10", 0.5), Cond("k", "b", Op.Gt, "10", 0.5)], minScore: 0.5);
        var ev = new[] { Ev("e1", "k", ("a", "50"), ("b", "1")) };

        Assert.Single(RuleEngine.Evaluate(ev, [rule], Registry()));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1,5")]
    public void Non_numeric_value_does_not_match(string actual)
    {
        var rule = Rule("r", [Cond("k", "a", Op.Gte, "0", 1.0)], minScore: 0.1);
        var ev = new[] { Ev("e1", "k", ("a", actual)) };

        Assert.Empty(RuleEngine.Evaluate(ev, [rule], Registry()));
    }

    [Fact]
    public void Non_numeric_rule_value_does_not_match()
    {
        var rule = Rule("r", [Cond("k", "a", Op.Lt, "lots", 1.0)], minScore: 0.1);
        var ev = new[] { Ev("e1", "k", ("a", "5")) };

        Assert.Empty(RuleEngine.Evaluate(ev, [rule], Registry()));
    }

    [Fact]
    public void Unknown_brick_ids_are_filtered()
    {
        var rule = Rule("r", [Cond("k", "a", Op.Exists, null, 1.0)], 0.5, Severity.Low, "perf.clean_temp", "ghost.brick");
        var ev = new[] { Ev("e1", "k", ("a", "1")) };

        var cause = Assert.Single(RuleEngine.Evaluate(ev, [rule], Registry("perf.clean_temp")));

        Assert.Equal(["perf.clean_temp"], cause.SuggestedBrickIds);
    }

    [Fact]
    public void Ordered_by_impact_then_confidence()
    {
        var low = Rule("low", [Cond("k", "a", Op.Exists, null, 1.0)], 0.1, Severity.Low);
        var highHalf = Rule("highHalf", [Cond("k", "a", Op.Exists, null, 0.5), Cond("k", "zz", Op.Exists, null, 0.5)], 0.1, Severity.High);
        var highFull = Rule("highFull", [Cond("k", "a", Op.Exists, null, 1.0)], 0.1, Severity.High);
        var ev = new[] { Ev("e1", "k", ("a", "1")) };

        var causes = RuleEngine.Evaluate(ev, [low, highHalf, highFull], Registry());

        Assert.Equal(["highFull", "highHalf", "low"], causes.Select(c => c.Id));
    }

    [Fact]
    public void Same_kind_conditions_must_match_one_evidence_item()
    {
        // قرص بيانات ممتلئ (غير نظامي) وقرص نظام فارغ: لا يجوز دمجهما في مطابقة كاملة.
        var rule = Rule(
            "disk",
            [Cond("disk.volume", "usedPercent", Op.Gte, "90", 0.7), Cond("disk.volume", "isSystem", Op.Eq, "true", 0.3)],
            minScore: 0.9);
        var ev = new[]
        {
            Ev("d", "disk.volume", ("usedPercent", "95"), ("isSystem", "false")),
            Ev("c", "disk.volume", ("usedPercent", "30"), ("isSystem", "true")),
        };

        Assert.Empty(RuleEngine.Evaluate(ev, [rule], Registry()));
    }

    [Fact]
    public void No_matching_evidence_gives_no_cause()
    {
        var rule = Rule("r", [Cond("k", "a", Op.Exists, null, 1.0)], minScore: 0.0);

        Assert.Empty(RuleEngine.Evaluate([], [rule], Registry()));
    }
}
