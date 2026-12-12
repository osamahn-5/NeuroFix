using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using static NeuroFix.Core.Tests.Diagnosis.DiagnosisTestHelpers;

namespace NeuroFix.Core.Tests.Diagnosis;

public class HealthCalculatorTests
{
    // يبني أسباباً مجموع عقوباتها = penalty بالضبط (حرجة بثقة جزئية).
    private static List<Cause> WithPenalty(double penalty)
    {
        var list = new List<Cause>();
        var remaining = penalty;
        while (remaining > 0)
        {
            var part = Math.Min(25, remaining);
            list.Add(CauseOf(Severity.Critical, part / 25));
            remaining -= part;
        }

        return list;
    }

    [Theory]
    [InlineData(10, 90, HealthBand.Excellent)]
    [InlineData(11, 89, HealthBand.Good)]
    [InlineData(30, 70, HealthBand.Good)]
    [InlineData(31, 69, HealthBand.NeedsAttention)]
    [InlineData(55, 45, HealthBand.NeedsAttention)]
    [InlineData(56, 44, HealthBand.Critical)]
    public void Health_bands_boundaries(double penalty, int score, HealthBand band)
    {
        var health = HealthCalculator.Compute(WithPenalty(penalty));

        Assert.Equal(score, health.Score);
        Assert.Equal(band, health.Band);
    }

    [Fact]
    public void No_causes_is_perfect()
    {
        var health = HealthCalculator.Compute([]);

        Assert.Equal(new HealthScore(100, HealthBand.Excellent, 0, 0), health);
    }

    [Fact]
    public void Penalties_by_severity_scaled_by_confidence()
    {
        var causes = new[]
        {
            CauseOf(Severity.High, 1.0),
            CauseOf(Severity.Medium, 0.5),
            CauseOf(Severity.Low, 1.0),
            CauseOf(Severity.Info, 1.0),
        };

        var health = HealthCalculator.Compute(causes);

        Assert.Equal(83, health.Score); // 100 - 12 - 3 - 2
        Assert.Equal(4, health.Issues);
        Assert.Equal(0, health.Critical);
    }

    [Fact]
    public void Score_never_below_zero_and_counts_critical()
    {
        var causes = Enumerable.Range(0, 10).Select(_ => CauseOf(Severity.Critical, 1.0)).ToList();

        var health = HealthCalculator.Compute(causes);

        Assert.Equal(0, health.Score);
        Assert.Equal(HealthBand.Critical, health.Band);
        Assert.Equal(10, health.Critical);
    }
}
