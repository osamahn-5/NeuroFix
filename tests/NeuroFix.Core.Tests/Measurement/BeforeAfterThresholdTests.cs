using NeuroFix.Core.Measurement;

namespace NeuroFix.Core.Tests.Measurement;

public class BeforeAfterThresholdTests
{
    private static readonly Metric M = new("m", "u", Direction.LowerIsBetter);

    [Fact]
    public void Old_overload_uses_default_threshold()
    {
        double[] before = [100, 100, 100];
        double[] after = [92, 92, 92];

        Assert.Equal(Verdict.NoChange, BeforeAfter.Compare(M, before, after).Verdict);
        Assert.Equal(Verdict.Improved, BeforeAfter.Compare(M, before, after, 0.05).Verdict);
        Assert.Equal(BeforeAfter.Compare(M, before, after).Verdict, BeforeAfter.Compare(M, before, after, BeforeAfter.Threshold).Verdict);
    }

    [Fact]
    public void Custom_threshold_applies_to_worse_too()
    {
        double[] before = [100, 100, 100];
        double[] after = [120, 120, 120];

        Assert.Equal(Verdict.Worse, BeforeAfter.Compare(M, before, after, 0.10).Verdict);
        Assert.Equal(Verdict.NoChange, BeforeAfter.Compare(M, before, after, 0.30).Verdict);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-0.1)]
    [InlineData(1)]
    [InlineData(double.NaN)]
    public void Invalid_threshold_throws(double threshold)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => BeforeAfter.Compare(M, [1, 1, 1], [1, 1, 1], threshold));
    }
}
