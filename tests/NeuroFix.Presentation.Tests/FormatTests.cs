namespace NeuroFix.Presentation.Tests;

public class FormatTests
{
    private static string Iso(string s) => "\u2066" + s + "\u2069";
    private static string Plain(string s) => s.Replace("\u2066", string.Empty).Replace("\u2069", string.Empty);

    private static readonly DateTimeOffset Now = new(2026, 12, 12, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Format_percent_and_size_invariant()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // ثقافة عربية: يجب أن تبقى الأرقام لاتينية والفاصلة العشرية نقطة.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("ar-SA");

            Assert.Equal(Iso("78%"), Format.Percent(0.78));
            Assert.Equal(Iso("0%"), Format.Percent(0));
            Assert.Equal(Iso("100%"), Format.Percent(1));
            Assert.Equal(Iso("6.2 GB"), Format.Size(6_657_199_309));
            Assert.Equal(Iso("17 GB"), Format.Size(17L * 1024 * 1024 * 1024));
            Assert.Equal(Iso("1.5 MB"), Format.Size(1_572_864));
            Assert.Equal(Iso("1.5 KB"), Format.Size(1536));
            Assert.Equal(Iso("512 B"), Format.Size(512));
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

        Assert.Equal(expected, Plain(Format.Relative(at, Now)));
    }

    [Fact]
    public void Day_time_uses_today_and_yesterday()
    {
        Assert.Equal("اليوم " + Iso("08:05"), Format.DayTime(new DateTimeOffset(2026, 12, 12, 8, 5, 0, TimeSpan.Zero), Now));
        Assert.Equal("أمس " + Iso("18:02"), Format.DayTime(new DateTimeOffset(2026, 12, 11, 18, 2, 0, TimeSpan.Zero), Now));
    }

    [Fact]
    public void Relative_isolates_the_number()
    {
        Assert.Equal("منذ " + Iso("3") + " دقائق", Format.Relative(Now.AddMinutes(-3), Now));
    }

    [Theory]
    [InlineData("الثقة: 78%", "الثقة: \u206678%\u2069")]
    [InlineData("متبقٍ 17 GB من 237", "متبقٍ \u206617 GB\u2069 من \u2066237\u2069")]
    [InlineData("58 ث", "\u206658 ث\u2069")]
    [InlineData("تحرير ~6 GB من الملفات", "تحرير \u2066~6 GB\u2069 من الملفات")]
    [InlineData("منذ 3 ثواني", "منذ \u20663\u2069 ثواني")]
    [InlineData("القرص C شبه ممتلئ (93%)", "القرص C شبه ممتلئ (\u206693%\u2069)")]
    [InlineData("بدون أرقام", "بدون أرقام")]
    public void Bidi_isolates_numeric_fragments(string input, string expected)
    {
        Assert.Equal(expected, Format.Bidi(input));
    }

    [Fact]
    public void Bidi_is_idempotent_and_null_safe()
    {
        var once = Format.Bidi("الثقة 78% و 6.2 GB");
        Assert.Equal(once, Format.Bidi(once));
        Assert.Equal(string.Empty, Format.Bidi(null));
        Assert.Equal(string.Empty, Format.Bidi(string.Empty));
    }
}
