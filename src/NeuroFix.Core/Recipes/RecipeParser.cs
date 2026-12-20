using System.Text.Json;
using System.Text.RegularExpressions;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Measurement;

namespace NeuroFix.Core.Recipes;

/// <summary>سبب رفض وصفة.</summary>
public enum RecipeRejectReason
{
    None,
    Malformed,
    UnknownField,
    BadTemplate,
    BadStatus,
    LimitsExceeded,
}

/// <summary>
/// محلّل الوصفة الصارم (العقد 1). لا يرمي استثناءً أبداً: أي شك = رفض.
/// <c>inPack: false</c> لملفات <c>lab/recipes</c> (الحالة ممنوعة والنتيجة <see cref="RecipeStatus.Proposed"/>)،
/// و<c>inPack: true</c> لوصفات <c>pack.json</c> (الحالة إلزامية: Approved مع نسبة Canary، أو Active بدونها).
/// </summary>
public static partial class RecipeParser
{
    public const int MaxIdLength = 80;
    public const int MaxProblemIds = 10;
    public const int MaxPreconditions = 10;
    public const int MaxConditions = 10;
    public const int MaxSteps = 20;
    public const int MaxForEach = 20;
    public const int MaxArgs = 10;
    public const int MaxArgValueLength = 256;
    public const int MaxConditionValueLength = 200;
    public const int MaxTitleLength = 120;
    public const int MaxExplanationLength = 2000;
    public const int MaxRisksLength = 1000;
    public const int MaxSources = 20;
    public const int MaxSourceTextLength = 500;
    public const int MaxArch = 4;
    public const int MaxExcludedBuilds = 50;
    public const double MinThreshold = 0.05;
    public const double MaxThreshold = 0.50;

    /// <summary>نسب Canary المسموحة فقط.</summary>
    public static IReadOnlyList<int> AllowedCanaryPercents { get; } = [5, 25, 100];

    private const int MaxDepth = 16;

    private static readonly string[] TopKeys =
    [
        "id", "version", "problemIds", "titleAr", "explanationAr", "risksAr",
        "preconditions", "steps", "verify", "rollbackPolicy", "applicability", "provenance",
    ];

    private static readonly string[] PackOnlyKeys = ["status", "canaryPercent"];
    private static readonly string[] MatchKeys = ["evidenceKind", "where"];
    private static readonly string[] ForEachKeys = ["evidenceKind", "where", "max"];
    private static readonly string[] ConditionKeys = ["field", "op", "value"];
    private static readonly string[] StepRequiredKeys = ["brickId", "args"];
    private static readonly string[] StepKeys = ["brickId", "args", "forEach"];
    private static readonly string[] VerifyKeys = ["metric", "direction", "threshold"];
    private static readonly string[] ApplicabilityKeys = ["minWindowsBuild", "maxWindowsBuild", "arch", "excludeBuilds"];
    private static readonly string[] ProvenanceKeys = ["sources", "evidenceScore"];
    private static readonly string[] SourceKeys = ["kind", "ref", "url"];
    private static readonly string[] SourceKinds = ["internal", "r1", "r2", "r3", "r4", "hypothesis"];

    [GeneratedRegex(@"\Arecipe(\.[a-z0-9_]+){2,4}\z", RegexOptions.CultureInvariant, 100)]
    internal static partial Regex RecipeIdRegex();

    // معرّفات القواعد واللبنات والمقاييس: مقاطع صغيرة مفصولة بنقاط (perf.disk_full، temp.user_mb).
    [GeneratedRegex(@"\A[a-z][a-z0-9_]*(\.[a-z0-9_]+){1,5}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex DottedIdRegex();

    // اسم حقل أو نوع دليل في الشروط والقوالب (العقد 1).
    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_.]{0,40}\z", RegexOptions.CultureInvariant, 100)]
    internal static partial Regex NameRegex();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9_]{0,40}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex ArgNameRegex();

    [GeneratedRegex(@"\A[a-z0-9_]{1,10}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex ArchRegex();

    // القالب يملأ قيمة المعامل كاملة أو لا شيء: {{item.<field>}} أو {{evidence.<kind>.<field>}}.
    [GeneratedRegex(@"\A\{\{item\.(?<field>[^{}]+)\}\}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex ItemTemplateRegex();

    [GeneratedRegex(@"\A\{\{evidence\.(?<path>[^{}]+)\}\}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex EvidenceTemplateRegex();

    public static RecipeRejectReason TryParse(JsonElement el, bool inPack, out Recipe? recipe)
    {
        recipe = null;
        try
        {
            var reason = ParseCore(el, inPack, out var parsed);
            if (reason == RecipeRejectReason.None)
            {
                recipe = parsed;
            }

            return reason;
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or FormatException or RegexMatchTimeoutException or ArgumentException)
        {
            return RecipeRejectReason.Malformed;
        }
    }

    /// <summary>
    /// يحلّل قيمة معامل في خطوة. القيمة إما نص حرفي لا يحوي <c>{{</c> ولا <c>}}</c>، أو قالب كامل.
    /// <paramref name="kind"/> فارغ = <c>{{item.field}}</c>. في <c>{{evidence.a.b.c}}</c> الحقل هو المقطع الأخير بعد آخر نقطة.
    /// </summary>
    internal static TemplateParse ParseArgValue(string value, out string? kind, out string? field)
    {
        kind = null;
        field = null;
        if (!value.Contains("{{", StringComparison.Ordinal) && !value.Contains("}}", StringComparison.Ordinal))
        {
            return TemplateParse.Literal;
        }

        var item = ItemTemplateRegex().Match(value);
        if (item.Success)
        {
            field = item.Groups["field"].Value;
            return NameRegex().IsMatch(field) ? TemplateParse.Item : TemplateParse.Bad;
        }

        var ev = EvidenceTemplateRegex().Match(value);
        if (ev.Success)
        {
            var path = ev.Groups["path"].Value;
            var dot = path.LastIndexOf('.');
            if (dot <= 0 || dot == path.Length - 1)
            {
                return TemplateParse.Bad;
            }

            kind = path[..dot];
            field = path[(dot + 1)..];
            return NameRegex().IsMatch(kind) && NameRegex().IsMatch(field) ? TemplateParse.Evidence : TemplateParse.Bad;
        }

        return TemplateParse.Bad;
    }

    private static RecipeRejectReason ParseCore(JsonElement root, bool inPack, out Recipe? recipe)
    {
        recipe = null;
        if (root.ValueKind != JsonValueKind.Object || HasDuplicatesOrTooDeep(root, 0))
        {
            return RecipeRejectReason.Malformed;
        }

        // الحالة أولاً: حقلا الحزمة ممنوعان خارجها، والحالة إلزامية داخلها.
        var status = RecipeStatus.Proposed;
        int? canary = null;
        var statusReason = ParseStatus(root, inPack, ref status, ref canary);
        if (statusReason != RecipeRejectReason.None)
        {
            return statusReason;
        }

        var keysReason = CheckKeys(root, TopKeys, inPack ? PackOnlyKeys : [], TopKeys);
        if (keysReason != RecipeRejectReason.None)
        {
            return keysReason;
        }

        var id = root.GetProperty("id");
        if (id.ValueKind != JsonValueKind.String || id.GetString()!.Length > MaxIdLength || !RecipeIdRegex().IsMatch(id.GetString()!))
        {
            return RecipeRejectReason.Malformed;
        }

        if (!TryInt(root.GetProperty("version"), out var version) || version < 1)
        {
            return RecipeRejectReason.Malformed;
        }

        var problemReason = ParseIdList(root.GetProperty("problemIds"), MaxProblemIds, out var problemIds);
        if (problemReason != RecipeRejectReason.None)
        {
            return problemReason;
        }

        var textReason = CheckText(root.GetProperty("titleAr"), MaxTitleLength);
        if (textReason == RecipeRejectReason.None)
        {
            textReason = CheckText(root.GetProperty("explanationAr"), MaxExplanationLength);
        }

        if (textReason == RecipeRejectReason.None)
        {
            textReason = CheckText(root.GetProperty("risksAr"), MaxRisksLength);
        }

        if (textReason != RecipeRejectReason.None)
        {
            return textReason;
        }

        var preReason = ParsePreconditions(root.GetProperty("preconditions"), out var preconditions);
        if (preReason != RecipeRejectReason.None)
        {
            return preReason;
        }

        var stepsReason = ParseSteps(root.GetProperty("steps"), out var steps);
        if (stepsReason != RecipeRejectReason.None)
        {
            return stepsReason;
        }

        var verifyReason = ParseVerify(root.GetProperty("verify"), out var verify);
        if (verifyReason != RecipeRejectReason.None)
        {
            return verifyReason;
        }

        var policyEl = root.GetProperty("rollbackPolicy");
        RollbackPolicy policy;
        switch (policyEl.ValueKind == JsonValueKind.String ? policyEl.GetString() : null)
        {
            case "auto":
                policy = RollbackPolicy.Auto;
                break;
            case "ask":
                policy = RollbackPolicy.Ask;
                break;
            case "none":
                policy = RollbackPolicy.None;
                break;
            default:
                return RecipeRejectReason.Malformed;
        }

        var appReason = ParseApplicability(root.GetProperty("applicability"), out var applicability);
        if (appReason != RecipeRejectReason.None)
        {
            return appReason;
        }

        var provReason = CheckProvenance(root.GetProperty("provenance"));
        if (provReason != RecipeRejectReason.None)
        {
            return provReason;
        }

        recipe = new Recipe(
            id.GetString()!,
            version,
            problemIds,
            preconditions,
            steps,
            verify!,
            policy,
            applicability!,
            status,
            canary);
        return RecipeRejectReason.None;
    }

    private static RecipeRejectReason ParseStatus(JsonElement root, bool inPack, ref RecipeStatus status, ref int? canary)
    {
        var hasStatus = root.TryGetProperty("status", out var statusEl);
        var hasCanary = root.TryGetProperty("canaryPercent", out var canaryEl);
        if (!inPack)
        {
            return hasStatus || hasCanary ? RecipeRejectReason.BadStatus : RecipeRejectReason.None;
        }

        if (!hasStatus || statusEl.ValueKind != JsonValueKind.String)
        {
            return RecipeRejectReason.BadStatus;
        }

        switch (statusEl.GetString())
        {
            case "Approved":
                if (!hasCanary || !TryInt(canaryEl, out var percent) || !AllowedCanaryPercents.Contains(percent))
                {
                    return RecipeRejectReason.BadStatus;
                }

                status = RecipeStatus.Approved;
                canary = percent;
                return RecipeRejectReason.None;
            case "Active":
                if (hasCanary)
                {
                    return RecipeRejectReason.BadStatus;
                }

                status = RecipeStatus.Active;
                return RecipeRejectReason.None;
            default:
                return RecipeRejectReason.BadStatus;
        }
    }

    private static RecipeRejectReason ParsePreconditions(JsonElement el, out IReadOnlyList<EvidenceMatch> result)
    {
        result = [];
        if (el.ValueKind != JsonValueKind.Array)
        {
            return RecipeRejectReason.Malformed;
        }

        if (el.GetArrayLength() > MaxPreconditions)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        var list = new List<EvidenceMatch>();
        foreach (var item in el.EnumerateArray())
        {
            var keys = CheckKeys(item, MatchKeys, [], MatchKeys);
            if (keys != RecipeRejectReason.None)
            {
                return keys;
            }

            if (!TryName(item.GetProperty("evidenceKind"), out var kind))
            {
                return RecipeRejectReason.Malformed;
            }

            var whereReason = ParseWhere(item.GetProperty("where"), out var where);
            if (whereReason != RecipeRejectReason.None)
            {
                return whereReason;
            }

            list.Add(new EvidenceMatch(kind, where));
        }

        result = list.AsReadOnly();
        return RecipeRejectReason.None;
    }

    private static RecipeRejectReason ParseWhere(JsonElement el, out IReadOnlyList<RecipeCondition> result)
    {
        result = [];
        if (el.ValueKind != JsonValueKind.Array)
        {
            return RecipeRejectReason.Malformed;
        }

        if (el.GetArrayLength() > MaxConditions)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        var list = new List<RecipeCondition>();
        foreach (var c in el.EnumerateArray())
        {
            var keys = CheckKeys(c, ConditionKeys, [], ConditionKeys);
            if (keys != RecipeRejectReason.None)
            {
                return keys;
            }

            if (!TryName(c.GetProperty("field"), out var field))
            {
                return RecipeRejectReason.Malformed;
            }

            var opEl = c.GetProperty("op");
            if (opEl.ValueKind != JsonValueKind.String || !TryOp(opEl.GetString()!, out var op))
            {
                return RecipeRejectReason.Malformed;
            }

            var valueEl = c.GetProperty("value");
            string? value;
            if (valueEl.ValueKind == JsonValueKind.Null)
            {
                // قيمة فارغة مسموحة فقط مع Exists؛ غير ذلك لن يتحقق الشرط أبداً = خطأ في الوصفة.
                if (op != Op.Exists)
                {
                    return RecipeRejectReason.Malformed;
                }

                value = null;
            }
            else if (valueEl.ValueKind == JsonValueKind.String)
            {
                value = valueEl.GetString()!;
                if (value.Length > MaxConditionValueLength)
                {
                    return RecipeRejectReason.LimitsExceeded;
                }
            }
            else
            {
                return RecipeRejectReason.Malformed;
            }

            list.Add(new RecipeCondition(field, op, value));
        }

        result = list.AsReadOnly();
        return RecipeRejectReason.None;
    }

    private static RecipeRejectReason ParseSteps(JsonElement el, out IReadOnlyList<RecipeStep> result)
    {
        result = [];
        if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() == 0)
        {
            return RecipeRejectReason.Malformed;
        }

        if (el.GetArrayLength() > MaxSteps)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        var list = new List<RecipeStep>();
        var budget = 0;
        foreach (var s in el.EnumerateArray())
        {
            var keys = CheckKeys(s, StepKeys, [], StepRequiredKeys);
            if (keys != RecipeRejectReason.None)
            {
                return keys;
            }

            var brickEl = s.GetProperty("brickId");
            if (brickEl.ValueKind != JsonValueKind.String || brickEl.GetString()!.Length > MaxIdLength
                || !DottedIdRegex().IsMatch(brickEl.GetString()!))
            {
                return RecipeRejectReason.Malformed;
            }

            RecipeForEach? forEach = null;
            if (s.TryGetProperty("forEach", out var feEl))
            {
                var feKeys = CheckKeys(feEl, ForEachKeys, [], ForEachKeys);
                if (feKeys != RecipeRejectReason.None)
                {
                    return feKeys;
                }

                if (!TryName(feEl.GetProperty("evidenceKind"), out var kind))
                {
                    return RecipeRejectReason.Malformed;
                }

                var whereReason = ParseWhere(feEl.GetProperty("where"), out var where);
                if (whereReason != RecipeRejectReason.None)
                {
                    return whereReason;
                }

                if (!TryInt(feEl.GetProperty("max"), out var max))
                {
                    return RecipeRejectReason.Malformed;
                }

                if (max is < 1 or > MaxForEach)
                {
                    return RecipeRejectReason.LimitsExceeded;
                }

                forEach = new RecipeForEach(kind, where, max);
            }

            // حد الخطوات بعد التوسيع: كل forEach يحسب بحدّه الأقصى، وكل خطوة عادية بواحد.
            budget += forEach?.Max ?? 1;
            if (budget > MaxSteps)
            {
                return RecipeRejectReason.LimitsExceeded;
            }

            var argsReason = ParseArgs(s.GetProperty("args"), forEach is not null, out var args);
            if (argsReason != RecipeRejectReason.None)
            {
                return argsReason;
            }

            list.Add(new RecipeStep(brickEl.GetString()!, args, forEach));
        }

        result = list.AsReadOnly();
        return RecipeRejectReason.None;
    }

    private static RecipeRejectReason ParseArgs(JsonElement el, bool inForEach, out IReadOnlyDictionary<string, string> result)
    {
        result = new Dictionary<string, string>(StringComparer.Ordinal).AsReadOnly();
        if (el.ValueKind != JsonValueKind.Object)
        {
            return RecipeRejectReason.Malformed;
        }

        var args = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in el.EnumerateObject())
        {
            if (!ArgNameRegex().IsMatch(p.Name) || p.Value.ValueKind != JsonValueKind.String)
            {
                return RecipeRejectReason.Malformed;
            }

            var value = p.Value.GetString()!;
            if (value.Length > MaxArgValueLength || args.Count >= MaxArgs)
            {
                return RecipeRejectReason.LimitsExceeded;
            }

            var kind = ParseArgValue(value, out _, out _);
            if (kind == TemplateParse.Bad || (kind == TemplateParse.Item && !inForEach))
            {
                return RecipeRejectReason.BadTemplate;
            }

            args.Add(p.Name, value);
        }

        result = args.AsReadOnly();
        return RecipeRejectReason.None;
    }

    private static RecipeRejectReason ParseVerify(JsonElement el, out RecipeVerify? verify)
    {
        verify = null;
        var keys = CheckKeys(el, VerifyKeys, [], VerifyKeys);
        if (keys != RecipeRejectReason.None)
        {
            return keys;
        }

        var metric = el.GetProperty("metric");
        if (metric.ValueKind != JsonValueKind.String || metric.GetString()!.Length > MaxIdLength
            || !DottedIdRegex().IsMatch(metric.GetString()!))
        {
            return RecipeRejectReason.Malformed;
        }

        var dirEl = el.GetProperty("direction");
        Direction direction;
        switch (dirEl.ValueKind == JsonValueKind.String ? dirEl.GetString() : null)
        {
            case "LowerIsBetter":
                direction = Direction.LowerIsBetter;
                break;
            case "HigherIsBetter":
                direction = Direction.HigherIsBetter;
                break;
            default:
                return RecipeRejectReason.Malformed;
        }

        var thEl = el.GetProperty("threshold");
        if (thEl.ValueKind != JsonValueKind.Number || !thEl.TryGetDouble(out var threshold) || !double.IsFinite(threshold))
        {
            return RecipeRejectReason.Malformed;
        }

        if (threshold is < MinThreshold or > MaxThreshold)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        verify = new RecipeVerify(metric.GetString()!, direction, threshold);
        return RecipeRejectReason.None;
    }

    private static RecipeRejectReason ParseApplicability(JsonElement el, out RecipeApplicability? result)
    {
        result = null;
        var keys = CheckKeys(el, ApplicabilityKeys, [], ApplicabilityKeys);
        if (keys != RecipeRejectReason.None)
        {
            return keys;
        }

        if (!TryInt(el.GetProperty("minWindowsBuild"), out var min) || min < 0)
        {
            return RecipeRejectReason.Malformed;
        }

        int? max = null;
        var maxEl = el.GetProperty("maxWindowsBuild");
        if (maxEl.ValueKind != JsonValueKind.Null)
        {
            if (!TryInt(maxEl, out var m) || m < min)
            {
                return RecipeRejectReason.Malformed;
            }

            max = m;
        }

        var archEl = el.GetProperty("arch");
        if (archEl.ValueKind != JsonValueKind.Array || archEl.GetArrayLength() == 0)
        {
            return RecipeRejectReason.Malformed;
        }

        if (archEl.GetArrayLength() > MaxArch)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        var arch = new List<string>();
        foreach (var a in archEl.EnumerateArray())
        {
            if (a.ValueKind != JsonValueKind.String || !ArchRegex().IsMatch(a.GetString()!) || arch.Contains(a.GetString()!))
            {
                return RecipeRejectReason.Malformed;
            }

            arch.Add(a.GetString()!);
        }

        var exEl = el.GetProperty("excludeBuilds");
        if (exEl.ValueKind != JsonValueKind.Array)
        {
            return RecipeRejectReason.Malformed;
        }

        if (exEl.GetArrayLength() > MaxExcludedBuilds)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        var excluded = new List<int>();
        foreach (var b in exEl.EnumerateArray())
        {
            if (!TryInt(b, out var build) || build < 0)
            {
                return RecipeRejectReason.Malformed;
            }

            excluded.Add(build);
        }

        result = new RecipeApplicability(min, max, arch.AsReadOnly(), excluded.AsReadOnly());
        return RecipeRejectReason.None;
    }

    /// <summary>المصادر لا تدخل <see cref="Recipe"/> (الجهاز لا يحتاجها) لكنها تُفحص بصرامة.</summary>
    private static RecipeRejectReason CheckProvenance(JsonElement el)
    {
        var keys = CheckKeys(el, ProvenanceKeys, [], ProvenanceKeys);
        if (keys != RecipeRejectReason.None)
        {
            return keys;
        }

        var sources = el.GetProperty("sources");
        if (sources.ValueKind != JsonValueKind.Array || sources.GetArrayLength() == 0)
        {
            return RecipeRejectReason.Malformed;
        }

        if (sources.GetArrayLength() > MaxSources)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        foreach (var s in sources.EnumerateArray())
        {
            var sk = CheckKeys(s, SourceKeys, [], SourceKeys);
            if (sk != RecipeRejectReason.None)
            {
                return sk;
            }

            var kind = s.GetProperty("kind");
            if (kind.ValueKind != JsonValueKind.String || !SourceKinds.Contains(kind.GetString(), StringComparer.Ordinal))
            {
                return RecipeRejectReason.Malformed;
            }

            var r = CheckText(s.GetProperty("ref"), MaxSourceTextLength);
            if (r != RecipeRejectReason.None)
            {
                return r;
            }

            var url = s.GetProperty("url");
            if (url.ValueKind == JsonValueKind.Null)
            {
                continue;
            }

            if (url.ValueKind != JsonValueKind.String)
            {
                return RecipeRejectReason.Malformed;
            }

            var text = url.GetString()!;
            if (text.Length > MaxSourceTextLength)
            {
                return RecipeRejectReason.LimitsExceeded;
            }

            if (!text.StartsWith("https://", StringComparison.Ordinal)
                || !Uri.TryCreate(text, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || text.Any(char.IsWhiteSpace))
            {
                return RecipeRejectReason.Malformed;
            }
        }

        var score = el.GetProperty("evidenceScore");
        if (score.ValueKind == JsonValueKind.Null)
        {
            return RecipeRejectReason.None;
        }

        return score.ValueKind == JsonValueKind.Number && score.TryGetDouble(out var v) && v is >= 0 and <= 1
            ? RecipeRejectReason.None
            : RecipeRejectReason.Malformed;
    }

    private static RecipeRejectReason ParseIdList(JsonElement el, int maxCount, out IReadOnlyList<string> ids)
    {
        ids = [];
        if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() == 0)
        {
            return RecipeRejectReason.Malformed;
        }

        if (el.GetArrayLength() > maxCount)
        {
            return RecipeRejectReason.LimitsExceeded;
        }

        var list = new List<string>();
        foreach (var item in el.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                return RecipeRejectReason.Malformed;
            }

            var id = item.GetString()!;
            if (id.Length > MaxIdLength || !DottedIdRegex().IsMatch(id) || list.Contains(id, StringComparer.Ordinal))
            {
                return RecipeRejectReason.Malformed;
            }

            list.Add(id);
        }

        ids = list.AsReadOnly();
        return RecipeRejectReason.None;
    }

    private static RecipeRejectReason CheckText(JsonElement el, int max)
    {
        if (el.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(el.GetString()))
        {
            return RecipeRejectReason.Malformed;
        }

        return el.GetString()!.Length > max ? RecipeRejectReason.LimitsExceeded : RecipeRejectReason.None;
    }

    /// <summary>كائن، كل مفاتيحه من <paramref name="allowed"/> أو <paramref name="extra"/>، وكل <paramref name="required"/> موجودة.</summary>
    private static RecipeRejectReason CheckKeys(JsonElement el, string[] allowed, string[] extra, string[] required)
    {
        if (el.ValueKind != JsonValueKind.Object)
        {
            return RecipeRejectReason.Malformed;
        }

        foreach (var p in el.EnumerateObject())
        {
            if (!allowed.Contains(p.Name, StringComparer.Ordinal) && !extra.Contains(p.Name, StringComparer.Ordinal))
            {
                return RecipeRejectReason.UnknownField;
            }
        }

        foreach (var name in required)
        {
            if (!el.TryGetProperty(name, out _))
            {
                return RecipeRejectReason.Malformed;
            }
        }

        return RecipeRejectReason.None;
    }

    private static bool TryName(JsonElement el, out string name)
    {
        name = string.Empty;
        if (el.ValueKind != JsonValueKind.String || !NameRegex().IsMatch(el.GetString()!))
        {
            return false;
        }

        name = el.GetString()!;
        return true;
    }

    private static bool TryInt(JsonElement el, out int value)
    {
        value = 0;
        return el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out value);
    }

    // أسماء Op حرفياً كما في محرك القواعد (حساسة لحالة الأحرف؛ لا أرقام).
    private static bool TryOp(string text, out Op op)
    {
        op = default;
        foreach (var candidate in Enum.GetValues<Op>())
        {
            if (string.Equals(candidate.ToString(), text, StringComparison.Ordinal))
            {
                op = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>مفتاح مكرر في أي كائن على أي عمق، أو عمق زائد = وصفة معطوبة.</summary>
    private static bool HasDuplicatesOrTooDeep(JsonElement el, int depth)
    {
        if (depth > MaxDepth)
        {
            return true;
        }

        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in el.EnumerateObject())
                {
                    if (!seen.Add(p.Name) || HasDuplicatesOrTooDeep(p.Value, depth + 1))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                foreach (var item in el.EnumerateArray())
                {
                    if (HasDuplicatesOrTooDeep(item, depth + 1))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }
}

/// <summary>نوع قيمة معامل في الوصفة.</summary>
internal enum TemplateParse
{
    Literal,
    Item,
    Evidence,
    Bad,
}
