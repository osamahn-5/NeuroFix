using System.Globalization;

namespace NeuroFix.Composition;

/// <summary>
/// نصوص الواجهة عبر مفاتيح ملفات resw (يمرّرها التطبيق). المفتاح غير الموجود يعود كما هو بدل الانهيار.
/// </summary>
public sealed class EngineText
{
    private readonly Func<string, string?> _lookup;

    public EngineText(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        _lookup = lookup;
    }

    public string Get(string key) => Find(key) ?? key;

    public string? Find(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var value = _lookup(key);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public string Fmt(string key, params object[] args)
    {
        var template = Get(key);
        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>مفتاح رسالة مثل <c>fix.perf.cleaned</c> يصبح مفتاح resw <c>Msg_fix_perf_cleaned</c>.</summary>
    public static string MessageResourceKey(string messageKey)
    {
        ArgumentNullException.ThrowIfNull(messageKey);
        return "Msg_" + messageKey.Replace('.', '_');
    }
}
