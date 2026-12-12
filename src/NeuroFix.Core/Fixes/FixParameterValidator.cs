using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Fixes;

/// <summary>مفاتيح الأخطاء الثابتة لمكتبة الإصلاحات (تُترجم في الواجهة).</summary>
public static class FixErrorKeys
{
    public const string ParamUnknown = "param.unknown";
    public const string ParamMissing = "param.missing";
    public const string ParamWrongType = "param.type";
    public const string ParamNotAllowed = "param.not_allowed";
    public const string ParamPattern = "param.pattern";
    public const string ParamTooLong = "param.too_long";
    public const string ParamForbiddenChars = "param.forbidden_chars";
    public const string PlanEmpty = "plan.empty";
    public const string PlanTooManySteps = "plan.too_many_steps";
    public const string PlanUnknownBrick = "plan.unknown_brick";
}

/// <summary>
/// يفحص معاملات لبنة إصلاح قبل أي تنفيذ. القيم غير موثوقة دائماً (قد تأتي من الذكاء الاصطناعي).
/// القاعدة: أي شك = رفض (fail closed).
/// </summary>
public static class FixParameterValidator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    // أحرف تُستخدم في حقن الأوامر؛ مرفوضة في كل القيم حتى لو لم يكن للمعامل Pattern.
    private static readonly SearchValues<char> ForbiddenChars = SearchValues.Create(";&|`$<>\"");

    // الأنماط تأتي من كود اللبنات (عددها محدود)، لذا التخزين المؤقت آمن.
    private static readonly ConcurrentDictionary<string, Regex> RegexCache = new(StringComparer.Ordinal);

    public static ValidationResult Validate(
        IReadOnlyList<FixParameterSpec> specs,
        IReadOnlyDictionary<string, string> args)
    {
        ArgumentNullException.ThrowIfNull(specs);
        ArgumentNullException.ThrowIfNull(args);

        // 1) أي اسم غير معرّف يرفض كل شيء.
        foreach (var name in args.Keys)
        {
            if (FindSpec(specs, name) is null)
            {
                return ValidationResult.Fail(FixErrorKeys.ParamUnknown);
            }
        }

        // 2) كل معامل معرّف: موجود إن كان مطلوباً، وقيمته صالحة إن وُجد.
        foreach (var spec in specs)
        {
            if (!TryGetArg(args, spec.Name, out var value))
            {
                if (spec.Required)
                {
                    return ValidationResult.Fail(FixErrorKeys.ParamMissing);
                }

                continue;
            }

            var result = ValidateValue(spec, value);
            if (!result.IsValid)
            {
                return result;
            }
        }

        return ValidationResult.Ok;
    }

    private static ValidationResult ValidateValue(FixParameterSpec spec, string? value)
    {
        if (value is null)
        {
            return ValidationResult.Fail(FixErrorKeys.ParamMissing);
        }

        if (value.Length > spec.MaxLength)
        {
            return ValidationResult.Fail(FixErrorKeys.ParamTooLong);
        }

        if (ContainsForbiddenChars(value))
        {
            return ValidationResult.Fail(FixErrorKeys.ParamForbiddenChars);
        }

        switch (spec.Type)
        {
            case ParamType.String:
                break;
            case ParamType.Int:
                if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
                {
                    return ValidationResult.Fail(FixErrorKeys.ParamWrongType);
                }

                break;
            case ParamType.Bool:
                if (!string.Equals(value, "true", StringComparison.Ordinal)
                    && !string.Equals(value, "false", StringComparison.Ordinal))
                {
                    return ValidationResult.Fail(FixErrorKeys.ParamWrongType);
                }

                break;
            case ParamType.Enum:
                if (spec.AllowedValues is null)
                {
                    return ValidationResult.Fail(FixErrorKeys.ParamNotAllowed);
                }

                break;
            default:
                return ValidationResult.Fail(FixErrorKeys.ParamWrongType);
        }

        if (spec.AllowedValues is not null && !IsAllowed(spec.AllowedValues, value))
        {
            return ValidationResult.Fail(FixErrorKeys.ParamNotAllowed);
        }

        if (spec.Pattern is not null && !MatchesFully(spec.Pattern, value))
        {
            return ValidationResult.Fail(FixErrorKeys.ParamPattern);
        }

        return ValidationResult.Ok;
    }

    private static FixParameterSpec? FindSpec(IReadOnlyList<FixParameterSpec> specs, string name)
    {
        foreach (var spec in specs)
        {
            if (string.Equals(spec.Name, name, StringComparison.Ordinal))
            {
                return spec;
            }
        }

        return null;
    }

    // مطابقة الاسم حرفياً (Ordinal) بغض النظر عن مقارن القاموس الممرَّر.
    private static bool TryGetArg(IReadOnlyDictionary<string, string> args, string name, out string? value)
    {
        foreach (var pair in args)
        {
            if (string.Equals(pair.Key, name, StringComparison.Ordinal))
            {
                value = pair.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    private static bool ContainsForbiddenChars(string value)
    {
        if (value.AsSpan().ContainsAny(ForbiddenChars))
        {
            return true;
        }

        foreach (var c in value)
        {
            if (char.IsControl(c) || IsInvisibleOrLineBreak(c))
            {
                return true;
            }
        }

        return false;
    }

    // تشديد إضافي: أحرف التنسيق غير المرئية (مثل U+202E لعكس اتجاه النص) وفواصل الأسطر U+2028/U+2029
    // ليست «أحرف تحكم» في .NET لكنها تُستخدم لإخفاء محتوى القيمة أو كسر الأسطر في السجلات.
    private static bool IsInvisibleOrLineBreak(char c) =>
        char.GetUnicodeCategory(c) is UnicodeCategory.Format
            or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator;

    private static bool IsAllowed(IReadOnlyList<string> allowedValues, string value)
    {
        foreach (var allowed in allowedValues)
        {
            if (string.Equals(allowed, value, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    // مطابقة كاملة للقيمة كلها (\A...\z) مع مهلة 100ms؛ نمط معطوب أو مهلة منتهية = رفض.
    private static bool MatchesFully(string pattern, string value)
    {
        try
        {
            var regex = RegexCache.GetOrAdd(pattern, static p => BuildFullMatchRegex(p));
            return regex.IsMatch(value);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static Regex BuildFullMatchRegex(string pattern)
    {
        // يُحلَّل النمط وحده أولاً: نمط غير متوازن الأقواس مثل "a)|(.*" سيصبح بعد التغليف
        // "\A(?:a)|(.*)\z" فيقبل أي قيمة. التحليل المنفرد يرميه كـ ArgumentException فيُرفض.
        _ = new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout);
        return new Regex(@"\A(?:" + pattern + @")\z", RegexOptions.CultureInvariant, RegexTimeout);
    }
}
