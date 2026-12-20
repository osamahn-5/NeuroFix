using System.Globalization;
using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Recipes;

namespace NeuroFix.Core.Knowledge;

/// <summary>
/// يحلّل بايتات <c>pack.json</c> (العقد 1) بصرامة. لا يرمي استثناءً أبداً.
/// تنبيه: هذا لا يتحقق من التوقيع؛ لا يُستدعى لبيانات خارجية إلا من <see cref="PackVerifier"/> بعد نجاح التوقيع.
/// </summary>
internal static class PackParser
{
    public const int SupportedFormat = 1;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 32 };

    public static PackRejectReason TryParse(ReadOnlyMemory<byte> json, out KnowledgePack? pack)
    {
        pack = null;

        // علامة BOM في بداية الملف (يضيفها بعض المحررين) لا تغيّر المعنى؛ التوقيع يشملها أصلاً لأنه على البايتات الخام.
        if (json.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            json = json[3..];
        }

        try
        {
            using var doc = JsonDocument.Parse(json, Options);
            return TryParse(doc.RootElement, out pack);
        }
        catch (JsonException)
        {
            return PackRejectReason.Malformed;
        }
    }

    private static PackRejectReason TryParse(JsonElement root, out KnowledgePack? pack)
    {
        pack = null;
        if (root.ValueKind != JsonValueKind.Object || HasDuplicateProperties(root))
        {
            return PackRejectReason.Malformed;
        }

        // الصيغة أولاً: حزمة بصيغة أحدث قد يختلف شكلها كلياً.
        if (!TryGetInt(root, "format", out var format))
        {
            return PackRejectReason.Malformed;
        }

        if (format != SupportedFormat)
        {
            return PackRejectReason.UnsupportedFormat;
        }

        if (!TryGetInt(root, "version", out var version) || version < 1
            || !TryGetString(root, "createdAt", out var createdAtText)
            || !DateTimeOffset.TryParse(createdAtText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var createdAt)
            || !TryGetString(root, "minAppVersion", out var minAppVersion)
            || AppVersion.TryParse(minAppVersion) is null)
        {
            return PackRejectReason.Malformed;
        }

        // القواعد بنفس صيغة RuleLoader حرفياً. الحزمة موقّعة، فأي قاعدة معطوبة أو مكررة = خطأ من المطوّر
        // يرفض الحزمة كلها (بدل تجاهل القاعدة بصمت كما يفعل RuleLoader مع الملفات المحلية).
        if (!root.TryGetProperty("rules", out var rulesEl) || rulesEl.ValueKind != JsonValueKind.Array)
        {
            return PackRejectReason.Malformed;
        }

        var rules = RuleLoader.Load(rulesEl.GetRawText());
        if (rules.Count != rulesEl.GetArrayLength())
        {
            return PackRejectReason.Malformed;
        }

        // الوصفات بنفس المحلّل الصارم (inPack: true). وصفة واحدة معطوبة أو معرّف مكرر = الحزمة كلها مرفوضة.
        var recipes = new List<Recipe>();
        if (root.TryGetProperty("recipes", out var recipesEl))
        {
            if (recipesEl.ValueKind != JsonValueKind.Array)
            {
                return PackRejectReason.Malformed;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in recipesEl.EnumerateArray())
            {
                if (RecipeParser.TryParse(r, inPack: true, out var recipe) != RecipeRejectReason.None
                    || recipe is null
                    || !ids.Add(recipe.Id))
                {
                    return PackRejectReason.Malformed;
                }

                recipes.Add(recipe);
            }
        }

        var suspended = Suspensions.None;
        if (root.TryGetProperty("suspended", out var suspEl))
        {
            if (suspEl.ValueKind != JsonValueKind.Object
                || !TryGetIdList(suspEl, "brickIds", out var brickIds)
                || !TryGetIdList(suspEl, "recipeIds", out var recipeIds))
            {
                return PackRejectReason.Malformed;
            }

            suspended = new Suspensions(brickIds, recipeIds);
        }

        string? notes = null;
        if (root.TryGetProperty("notes", out var notesEl))
        {
            if (notesEl.ValueKind == JsonValueKind.String)
            {
                notes = notesEl.GetString();
            }
            else if (notesEl.ValueKind != JsonValueKind.Null)
            {
                return PackRejectReason.Malformed;
            }
        }

        pack = new KnowledgePack(format, version, createdAt, minAppVersion, rules, recipes.AsReadOnly(), suspended, notes);
        return PackRejectReason.None;
    }

    /// <summary>
    /// مفتاح مكرر في **أي** كائن على أي عمق (القواعد، الشروط، الإيقاف، الوصفات...) = حزمة معطوبة:
    /// قارئان مختلفان قد يختاران قيمتين مختلفتين للمفتاح نفسه. العمق محدود بـ MaxDepth.
    /// </summary>
    private static bool HasDuplicateProperties(JsonElement el)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in el.EnumerateObject())
                {
                    if (!seen.Add(p.Name) || HasDuplicateProperties(p.Value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                foreach (var item in el.EnumerateArray())
                {
                    if (HasDuplicateProperties(item))
                    {
                        return true;
                    }
                }

                return false;
            default:
                return false;
        }
    }

    private static bool TryGetInt(JsonElement el, string name, out int value)
    {
        value = 0;
        return el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out value);
    }

    private static bool TryGetString(JsonElement el, string name, out string value)
    {
        value = string.Empty;
        if (el.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.GetString()))
        {
            value = p.GetString()!;
            return true;
        }

        return false;
    }

    /// <summary>قائمة معرّفات اختيارية: غيابها = فارغة؛ وجودها بغير مصفوفة نصوص غير فارغة = معطوبة.</summary>
    private static bool TryGetIdList(JsonElement el, string name, out IReadOnlyList<string> ids)
    {
        ids = [];
        if (!el.TryGetProperty(name, out var arr))
        {
            return true;
        }

        if (arr.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var list = new List<string>();
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString()))
            {
                return false;
            }

            list.Add(item.GetString()!);
        }

        ids = list.AsReadOnly();
        return true;
    }
}

/// <summary>مقارنة إصدارات التطبيق (major.minor[.build[.revision]]، مع تجاهل لاحقة -beta أو +meta).</summary>
internal static class AppVersion
{
    public static Version? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var cut = text.IndexOfAny(['-', '+']);
        var core = cut >= 0 ? text[..cut] : text;
        if (!Version.TryParse(core, out var v))
        {
            return null;
        }

        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }
}
