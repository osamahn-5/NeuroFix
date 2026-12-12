using NeuroFix.Core.Measurement;

namespace NeuroFix.Core.Tests.Measurement;

public sealed class BeforeAfterTests
{
    private static readonly Metric Lower = new("cpu", "unit.percent", Direction.LowerIsBetter);
    private static readonly Metric Higher = new("free", "unit.mb", Direction.HigherIsBetter);

    [Fact]
    public void Single_noisy_sample_is_not_worse()
    {
        var c = BeforeAfter.Compare(Lower, [100, 100, 100], [100, 100, 300]);

        Assert.Equal(Verdict.NoChange, c.Verdict);
    }

    [Fact]
    public void Median_worse_but_one_sample_not_worse_is_no_change()
    {
        var c = BeforeAfter.Compare(Lower, [100, 100, 100], [100, 150, 150]);

        Assert.Equal(Verdict.NoChange, c.Verdict);
    }

    [Fact]
    public void Three_consistently_worse_samples_is_worse()
    {
        var c = BeforeAfter.Compare(Lower, [100, 100, 100], [150, 160, 170]);

        Assert.Equal(Verdict.Worse, c.Verdict);
        Assert.Equal(60, c.ChangePercent, 6);
    }

    [Fact]
    public void Lower_is_better_improvement_detected()
    {
        var c = BeforeAfter.Compare(Lower, [100, 100, 100], [50, 60, 55]);

        Assert.Equal(Verdict.Improved, c.Verdict);
    }

    [Fact]
    public void Fewer_than_three_samples_inconclusive()
    {
        Assert.Equal(Verdict.Inconclusive, BeforeAfter.Compare(Lower, [100, 100], [50, 50, 50]).Verdict);
        Assert.Equal(Verdict.Inconclusive, BeforeAfter.Compare(Lower, [100, 100, 100], [50]).Verdict);
        Assert.Equal(Verdict.Inconclusive, BeforeAfter.Compare(Lower, [], []).Verdict);
    }

    [Fact]
    public void Higher_is_better_direction_respected()
    {
        Assert.Equal(Verdict.Improved, BeforeAfter.Compare(Higher, [100, 100, 100], [150, 150, 150]).Verdict);
        Assert.Equal(Verdict.Worse, BeforeAfter.Compare(Higher, [100, 100, 100], [50, 60, 70]).Verdict);
    }

    [Fact]
    public void Change_below_threshold_is_no_change()
    {
        Assert.Equal(Verdict.NoChange, BeforeAfter.Compare(Lower, [100, 100, 100], [105, 105, 105]).Verdict);
    }

    [Fact]
    public void Non_finite_or_zero_baseline_is_inconclusive()
    {
        Assert.Equal(Verdict.Inconclusive, BeforeAfter.Compare(Lower, [100, double.NaN, 100], [1, 1, 1]).Verdict);
        Assert.Equal(Verdict.Inconclusive, BeforeAfter.Compare(Lower, [0, 0, 0], [5, 5, 5]).Verdict);
    }

    [Fact]
    public async Task Sampling_collects_count_values_and_waits_between_them()
    {
        var time = new ImmediateTimeProvider();
        var sampler = new SequenceSampler(Lower, [1, 2, 3]);

        var values = await BeforeAfter.SampleAsync(sampler, 3, TimeSpan.FromSeconds(2), time, CancellationToken.None);

        Assert.Equal([1d, 2d, 3d], values);
        Assert.Equal([TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2)], time.Delays);
    }

    [Fact]
    public async Task Sampling_rejects_non_positive_count()
    {
        var sampler = new SequenceSampler(Lower, [1]);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            BeforeAfter.SampleAsync(sampler, 0, TimeSpan.Zero, TimeProvider.System, CancellationToken.None));
    }

    private sealed class SequenceSampler : IMetricSampler
    {
        private readonly Queue<double> _values;

        public SequenceSampler(Metric metric, IEnumerable<double> values)
        {
            Metric = metric;
            _values = new Queue<double>(values);
        }

        public Metric Metric { get; }

        public Task<double> SampleAsync(CancellationToken ct) => Task.FromResult(_values.Dequeue());
    }
}
