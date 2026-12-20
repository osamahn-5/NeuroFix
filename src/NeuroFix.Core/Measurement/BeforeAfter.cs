namespace NeuroFix.Core.Measurement;

public enum Direction
{
    LowerIsBetter,
    HigherIsBetter,
}

public sealed record Metric(string Key, string UnitKey, Direction Direction);

public interface IMetricSampler
{
    Metric Metric { get; }

    Task<double> SampleAsync(CancellationToken ct);
}

public enum Verdict
{
    Improved,
    NoChange,
    Worse,
    Inconclusive,
}

/// <summary><see cref="ChangePercent"/> نسبة تغير الوسيط (بعد مقابل قبل) بإشارتها الخام، بالنسبة المئوية.</summary>
public sealed record Comparison(Metric Metric, double Before, double After, double ChangePercent, Verdict Verdict);

/// <summary>
/// قياس قبل/بعد: الحكم بالوسيط. «أسوأ» فقط إذا ساء الوسيط فوق العتبة وكل قياسات «بعد» أسوأ من وسيط «قبل»
/// (قياس واحد متذبذب لا يكفي). أقل من 3 قياسات في أي جهة = غير حاسم.
/// </summary>
public static class BeforeAfter
{
    public const int Samples = 3;
    public const double Threshold = 0.10;

    public static async Task<IReadOnlyList<double>> SampleAsync(
        IMetricSampler s,
        int count,
        TimeSpan gap,
        TimeProvider t,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(t);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (gap < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(gap), gap, "Gap must not be negative.");
        }

        var values = new List<double>(count);
        for (var i = 0; i < count; i++)
        {
            if (i > 0 && gap > TimeSpan.Zero)
            {
                await Task.Delay(gap, t, ct).ConfigureAwait(false);
            }

            values.Add(await s.SampleAsync(ct).ConfigureAwait(false));
        }

        return values;
    }

    public static Comparison Compare(Metric m, IReadOnlyList<double> before, IReadOnlyList<double> after) =>
        Compare(m, before, after, Threshold);

    /// <summary>نفس الحكم بعتبة خاصة (عتبة الوصفة). العتبة يجب أن تكون بين 0 و1 (حصرياً).</summary>
    public static Comparison Compare(Metric m, IReadOnlyList<double> before, IReadOnlyList<double> after, double threshold)
    {
        if (!double.IsFinite(threshold) || threshold <= 0 || threshold >= 1)
        {
            throw new ArgumentOutOfRangeException(nameof(threshold), threshold, "Threshold must be in (0, 1).");
        }

        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var medBefore = before.Count > 0 ? Median(before) : 0;
        var medAfter = after.Count > 0 ? Median(after) : 0;

        if (before.Count < Samples || after.Count < Samples
            || !before.All(double.IsFinite) || !after.All(double.IsFinite)
            || medBefore == 0)
        {
            // قياسات ناقصة/غير صالحة، أو أساس صفري لا تُحسب له نسبة: لا حكم.
            return new Comparison(m, medBefore, medAfter, 0, Verdict.Inconclusive);
        }

        var ratio = (medAfter - medBefore) / Math.Abs(medBefore);
        var improvement = m.Direction == Direction.LowerIsBetter ? -ratio : ratio;

        Verdict verdict;
        if (improvement >= threshold)
        {
            verdict = Verdict.Improved;
        }
        else if (improvement <= -threshold && after.All(a => IsWorse(m.Direction, a, medBefore)))
        {
            verdict = Verdict.Worse;
        }
        else
        {
            verdict = Verdict.NoChange;
        }

        return new Comparison(m, medBefore, medAfter, ratio * 100, verdict);
    }

    private static bool IsWorse(Direction direction, double value, double reference) =>
        direction == Direction.LowerIsBetter ? value > reference : value < reference;

    private static double Median(IReadOnlyList<double> values)
    {
        var sorted = values.Order().ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }
}
