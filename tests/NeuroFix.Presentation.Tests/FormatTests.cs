namespace NeuroFix.Presentation.Tests;

public class FormatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Format_percent_and_size_invariant()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // ثقافة عربية: يجب أن تبقى الأرقام لاتينية والفاصلة العشرية نقطة.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-SA");

            Assert.Equal("78%", Format.Percent(0.78));
            Assert.Equal("0%", Format.Percent(0));
            Assert.Equal("100%", Format.Percent(1));
            Assert.Equal("6.2 GB", Format.Size(6_657_199_309));
            Assert.Equal("17 GB", Format.Size(17L * 1024 * 1024 * 1024));
            Assert.Equal("1.5 MB", Format.Size(1_572_864));
            Assert.Equal("1.5 KB", Format.Size(1536));
            Assert.Equal("512 B", Format.Size(512));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData(0, 3, "منذ 3 دقائق")]
    [InlineData(0, 1, "منذ دقيقة")]
    [InlineData(1, 0, "منذ ساعة")]
    [InlineData(2, 0, "منذ ساعتين")]
    [InlineData(24, 0, "أمس")]
    [InlineData(48, 0, "قبل يومين")]
    [InlineData(96, 0, "قبل 4 أيام")]
    [InlineData(168, 0, "قبل أسبوع")]
    public void Relative_time_arabic_phrases(int hours, int minutes, string expected)
    {
        var at = Now - TimeSpan.FromHours(hours) - TimeSpan.FromMinutes(minutes);

        Assert.Equal(expected, Format.Relative(at, Now));
    }

    [Fact]
    public void Day_time_uses_today_and_yesterday()
    {
        Assert.Equal("اليوم 08:05", Format.DayTime(new DateTimeOffset(2026, 12, 12, 8, 5, 0, TimeSpan.Zero), Now));
        Assert.Equal("أمس 18:02", Format.DayTime(new DateTimeOffset(2026, 12, 11, 18, 2, 0, TimeSpan.Zero), Now));
    }
}
