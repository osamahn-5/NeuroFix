using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Core.Execution;

/// <summary>
/// ما يُرسل للمساعد بصلاحيات مدير: الخطة فقط. لا أوامر، لا مسارات تنفيذ.
/// <see cref="RequestId"/> = Guid بصيغة "N" (32 حرفاً ست عشرياً).
/// </summary>
public sealed record ElevationRequest(int Version, FixPlan Plan, string RequestId);

/// <summary>نتيجة خطوة واحدة (أو تراجع عنها) داخل المساعد، بالترتيب الزمني.</summary>
public sealed record ElevationStepResult(
    int StepIndex,
    string BrickId,
    AuditOutcome Outcome,
    string MessageKey,
    string? SnapshotJson);

/// <summary>
/// رد المساعد. <see cref="Accepted"/> = الخطة اجتازت التحقق ونُفّذت (قد تفشل خطوة ويُتراجع عنها).
/// عند الرفض: <see cref="RejectKey"/> مفتاح ثابت ولا تُنفّذ أي خطوة.
/// </summary>
public sealed record ElevationResponse(
    string RequestId,
    bool Accepted,
    string? RejectKey,
    IReadOnlyList<ElevationStepResult> Steps);

/// <summary>
/// تحويل رسائل المساعد من وإلى JSON. القراءة صارمة: أي خلل (حجم، حقل مجهول، مكرر، null، صيغة)
/// يعيد <c>null</c> بدل رمي استثناء. المحتوى غير موثوق دائماً ويُعاد التحقق من الخطة بعد الفك.
/// </summary>
public static partial class ElevationEnvelope
{
    /// <summary>الإصدار الوحيد المقبول حالياً.</summary>
    public const int CurrentVersion = 1;

    /// <summary>الحد الأقصى لحجم الرسالة (بايت UTF-8).</summary>
    public const int MaxBytes = 64 * 1024;

    private const int MaxIdLength = 64;
    private const int MaxKeyLength = 128;

    /// <summary>الحد الأقصى لطول معرّف الوصفة (العقد 1).</summary>
    public const int MaxRecipeIdLength = 80;

    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static string Serialize(ElevationRequest r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return JsonSerializer.Serialize(r, Options);
    }

    public static string Serialize(ElevationResponse r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return JsonSerializer.Serialize(r, Options);
    }

    /// <summary>يعيد <c>null</c> عند أي خلل، ومنه تجاوز <see cref="MaxBytes"/>.</summary>
    public static ElevationRequest? TryDeserialize(string json)
    {
        if (!IsWithinSize(json))
        {
            return null;
        }

        ElevationRequest? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ElevationRequest>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }

        return parsed is null ? null : Sanitize(parsed);
    }

    /// <summary>يعيد <c>null</c> عند أي خلل، ومنه تجاوز <see cref="MaxBytes"/>.</summary>
    public static ElevationResponse? TryDeserializeResponse(string json)
    {
        if (!IsWithinSize(json))
        {
            return null;
        }

        ElevationResponse? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<ElevationResponse>(json, Options);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }

        return parsed is null ? null : Sanitize(parsed);
    }

    /// <summary>Guid بصيغة "N" بالضبط: 32 حرفاً ست عشرياً بلا شرطات.</summary>
    public static bool IsValidRequestId(string? requestId) =>
        requestId is { Length: 32 } && Guid.TryParseExact(requestId, "N", out _);

    /// <summary>معرّفات ومفاتيح: أحرف لاتينية وأرقام و<c>. _ -</c> فقط.</summary>
    public static bool IsSafeToken(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length > maxLength)
        {
            return false;
        }

        foreach (var c in value)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>معرّف وصفة صالح: ≤ 80 حرفاً بنمط <c>^recipe(\.[a-z0-9_]+){2,4}$</c>.</summary>
    public static bool IsValidRecipeId(string? recipeId) =>
        recipeId is { Length: > 0 and <= MaxRecipeIdLength } && RecipeIdPattern().IsMatch(recipeId);

    [GeneratedRegex("\\Arecipe(\\.[a-z0-9_]+){2,4}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex RecipeIdPattern();

    private static bool IsWithinSize(string? json)
    {
        if (json is null || json.Length > MaxBytes)
        {
            return false;
        }

        try
        {
            return new UTF8Encoding(false, true).GetByteCount(json) <= MaxBytes;
        }
        catch (ArgumentException)
        {
            // نص فيه أنصاف أزواج UTF-16 غير صالحة.
            return false;
        }
    }

    // نسخة دفاعية: قوائم وقواميس جديدة غير قابلة للتعديل، مع رفض أي null أو قيمة خارج الصيغة.
    private static ElevationRequest? Sanitize(ElevationRequest r)
    {
        if (r.Version != CurrentVersion || !IsValidRequestId(r.RequestId) || r.Plan is null)
        {
            return null;
        }

        var plan = r.Plan;
        if (!IsSafeToken(plan.Id, MaxIdLength) || !IsSafeToken(plan.ReasonKey, MaxKeyLength) || plan.Steps is null)
        {
            return null;
        }

        // RecipeId اختياري: غيابه أو null مقبول، وإلا يجب أن يطابق صيغة معرّف الوصفة.
        if (plan.RecipeId is not null && !IsValidRecipeId(plan.RecipeId))
        {
            return null;
        }

        var steps = new FixStep[plan.Steps.Count];
        for (var i = 0; i < steps.Length; i++)
        {
            var step = plan.Steps[i];
            if (step is null || step.BrickId is null || step.Args is null)
            {
                return null;
            }

            var args = new Dictionary<string, string>(step.Args.Count, StringComparer.Ordinal);
            foreach (var pair in step.Args)
            {
                if (pair.Key is null || pair.Value is null || !args.TryAdd(pair.Key, pair.Value))
                {
                    return null;
                }
            }

            steps[i] = new FixStep(step.BrickId, new ReadOnlyDictionary<string, string>(args));
        }

        return new ElevationRequest(
            r.Version,
            new FixPlan(plan.Id, Array.AsReadOnly(steps), plan.ReasonKey, plan.RecipeId),
            r.RequestId);
    }

    private static ElevationResponse? Sanitize(ElevationResponse r)
    {
        // RequestId فارغ مسموح فقط حين تعذّر فك الطلب أصلاً (رفض قبل معرفة المعرّف).
        var idOk = r.RequestId is not null && (r.RequestId.Length == 0 || IsValidRequestId(r.RequestId));
        if (!idOk || r.Steps is null)
        {
            return null;
        }

        if (r.Accepted == (r.RejectKey is not null))
        {
            return null;
        }

        if (r.RejectKey is not null && !IsSafeToken(r.RejectKey, MaxKeyLength))
        {
            return null;
        }

        var steps = new ElevationStepResult[r.Steps.Count];
        for (var i = 0; i < steps.Length; i++)
        {
            var s = r.Steps[i];
            if (s is null
                || s.StepIndex < 0
                || s.BrickId is null
                || s.MessageKey is null
                || !Enum.IsDefined(s.Outcome))
            {
                return null;
            }

            steps[i] = s;
        }

        return new ElevationResponse(r.RequestId!, r.Accepted, r.RejectKey, Array.AsReadOnly(steps));
    }

    private static JsonSerializerOptions CreateOptions()
    {
        // Strict: لا حقول مجهولة، لا تكرار، احترام null، معاملات المُنشئ إلزامية، أسماء حساسة لحالة الأحرف.
        var options = new JsonSerializerOptions(JsonSerializerOptions.Strict)
        {
            MaxDepth = 8,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.Strict,
            ReadCommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false,
            WriteIndented = false,
        };
        options.Converters.Add(new JsonStringEnumConverter<AuditOutcome>(namingPolicy: null, allowIntegerValues: false));
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
