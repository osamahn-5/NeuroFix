using System.Globalization;
using System.Text.RegularExpressions;

namespace NeuroFix.Presentation;

/// <summary>تنسيق الأرقام والأوقات: أرقام لاتينية دائماً (InvariantCulture) ونصوص عربية.</summary>
public static class Format
{
    private const double Kb = 1024d;
    private const double Mb = Kb * 1024d;
    private const double Gb = Mb * 1024d;

    /// <summary>بداية عزل اتجاهي لاتيني (LRI).</summary>
    public const char Lri = '\u2066';

    /// <summary>نهاية العزل الاتجاهي (PDI).</summary>
    public const char Pdi = '\u2069';

    // رقم (مع فواصل عشرية أو وقت أو تاريخ) تتبعه وحدة اختيارية: % أو GB أو ث ... ولا تتبعها حروف.
    private static readonly Regex NumericFragment = new(
        @"[+~]?\d+(?:[.:/\-]\d+)*(?:\s?(?:%|(?:TB|GB|MB|KB|B|ث)(?!\p{L})))?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// يعزل كل جزء رقمي (رقم + وحدة) داخل نص عربي بـ LRI…PDI حتى يظهر «78%» لا «%78».
    /// آمن للاستدعاء المتكرر: يزيل العزل السابق ثم يعيده.
    /// </summary>
    public static string Bidi(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var clean = text.Replace(Lri.ToString(), string.Empty).Replace(Pdi.ToString(), string.Empty);
        return NumericFragment.Replace(clean, m => Lri + m.Value + Pdi);
    }

    /// <summary>0.78 يصبح «78%» (معزولة اتجاهياً).</summary>
    public static string Percent(double fraction)
    {
        var value = Math.Round(fraction * 100d, MidpointRounding.AwayFromZero);
        return Bidi(value.ToString("0", CultureInfo.InvariantCulture) + "%");
    }

    /// <summary>حجم بالبايت إلى نص مثل «6.2 GB» أو «17 GB» (رقم عشري واحد كحد أقصى).</summary>
    public static string Size(long bytes)
    {
        return Bidi(SizePlain(bytes));
    }

    private static string SizePlain(long bytes)
    {
        var abs = Math.Abs((double)bytes);
        if (abs >= Gb)
        {
            return Number(bytes / Gb) + " GB";
        }

        if (abs >= Mb)
        {
            return Number(bytes / Mb) + " MB";
        }

        if (abs >= Kb)
        {
            return Number(bytes / Kb) + " KB";
        }

        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }

    /// <summary>وقت نسبي بالعربية: «منذ 3 دقائق»، «أمس»، «قبل يومين»، «قبل أسبوع».</summary>
    public static string Relative(DateTimeOffset at, DateTimeOffset now) => Bidi(RelativePlain(at, now));

    private static string RelativePlain(DateTimeOffset at, DateTimeOffset now)
    {
        var diff = now - at;
        if (diff < TimeSpan.FromMinutes(1))
        {
            return "الآن";
        }

        if (diff < TimeSpan.FromHours(1))
        {
            return Since((int)diff.TotalMinutes, "دقيقة", "دقيقتين", "دقائق", "دقيقة");
        }

        if (diff < TimeSpan.FromDays(1))
        {
            return Since((int)diff.TotalHours, "ساعة", "ساعتين", "ساعات", "ساعة");
        }

        var days = (int)diff.TotalDays;
        if (days == 1)
        {
            return "أمس";
        }

        if (days < 7)
        {
            return Ago(days, "يوم", "يومين", "أيام", "يوماً");
        }

        if (days < 30)
        {
            return Ago(days / 7, "أسبوع", "أسبوعين", "أسابيع", "أسبوعاً");
        }

        return Ago(days / 30, "شهر", "شهرين", "أشهر", "شهراً");
    }

    /// <summary>«اليوم 23:16» أو «أمس 18:02» أو تاريخ كامل لما هو أقدم.</summary>
    public static string DayTime(DateTimeOffset at, DateTimeOffset now) => Bidi(DayTimePlain(at, now));

    private static string DayTimePlain(DateTimeOffset at, DateTimeOffset now)
    {
        var time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        var dayDiff = (now.ToOffset(at.Offset).Date - at.Date).Days;
        return dayDiff switch
        {
            0 => "اليوم " + time,
            1 => "أمس " + time,
            _ => at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + time,
        };
    }

    private static string Number(double value) =>
        Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture);

    private static string Since(int n, string one, string two, string few, string many) =>
        "منذ " + Count(n, one, two, few, many);

    private static string Ago(int n, string one, string two, string few, string many) =>
        "قبل " + Count(n, one, two, few, many);

    // العدد 1 والعدد 2 لهما صيغتان خاصتان في العربية، و3 إلى 10 جمع، وما فوق ذلك مفرد منصوب.
    private static string Count(int n, string one, string two, string few, string many) => n switch
    {
        1 => one,
        2 => two,
        >= 3 and <= 10 => n.ToString(CultureInfo.InvariantCulture) + " " + few,
        _ => n.ToString(CultureInfo.InvariantCulture) + " " + many,
    };
}
