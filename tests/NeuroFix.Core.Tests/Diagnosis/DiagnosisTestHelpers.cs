using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Core.Tests.Diagnosis;

internal static class DiagnosisTestHelpers
{
    public static Evidence Ev(string id, string kind, params (string Key, string Value)[] data) =>
        new(id, SectionId.Performance, kind, "s", data.ToDictionary(d => d.Key, d => d.Value), DateTimeOffset.UnixEpoch);

    public static FixRegistry Registry(params string[] ids) => new(ids.Select(i => new FakeBrick(i)));

    public static DiagnosisRule Rule(
        string id,
        IReadOnlyList<Condition> conditions,
        double minScore = 0.5,
        Severity impact = Severity.Medium,
        params string[] bricks) =>
        new(id, SectionId.Performance, "t." + id, impact, conditions, minScore, bricks);

    public static Condition Cond(string kind, string field, Op op, string? value, double weight) =>
        new(kind, field, op, value, weight);

    public static Cause CauseOf(Severity impact, double confidence) =>
        new("c", "t", confidence, impact, [], []);
}
