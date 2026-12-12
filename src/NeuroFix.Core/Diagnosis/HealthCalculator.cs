using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Diagnosis;

public enum HealthBand
{
    Excellent,
    Good,
    NeedsAttention,
    Critical,
}

/// <summary>مؤشر الصحة: 0..100 مع الحزمة وعدد المشاكل وعدد الحرجة منها.</summary>
public sealed record HealthScore(int Score, HealthBand Band, int Issues, int Critical);

public static class HealthCalculator
{
    public static HealthScore Compute(IReadOnlyList<Cause> causes)
    {
        ArgumentNullException.ThrowIfNull(causes);

        var penalty = 0.0;
        var critical = 0;
        foreach (var cause in causes)
        {
            penalty += Penalty(cause.Impact) * Math.Clamp(double.IsNaN(cause.Confidence) ? 0 : cause.Confidence, 0, 1);
            if (cause.Impact == Severity.Critical)
            {
                critical++;
            }
        }

        var score = (int)Math.Round(Math.Clamp(100 - penalty, 0, 100), MidpointRounding.AwayFromZero);
        return new HealthScore(score, BandFor(score), causes.Count, critical);
    }

    internal static HealthBand BandFor(int score) => score switch
    {
        >= 90 => HealthBand.Excellent,
        >= 70 => HealthBand.Good,
        >= 45 => HealthBand.NeedsAttention,
        _ => HealthBand.Critical,
    };

    private static double Penalty(Severity s) => s switch
    {
        Severity.Critical => 25,
        Severity.High => 12,
        Severity.Medium => 6,
        Severity.Low => 2,
        _ => 0,
    };
}
