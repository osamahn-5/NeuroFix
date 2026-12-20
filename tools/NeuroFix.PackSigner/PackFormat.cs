using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using NeuroFix.Core.Recipes;

namespace NeuroFix.PackSigner;

/// <summary>رقم إصدار الحزمة وعدد وصفاتها.</summary>
internal sealed record PackInfo(int Version, int RecipeCount);

/// <summary>ملخص أمر recipes.</summary>
internal sealed record RecipesSummary(int Total, int Active, int Approved, int SuspendedAdded, int SuspendedTotal, IReadOnlyList<string> AlsoSuspended);

/// <summary>التحقق من صيغة pack.json (العقد 1، الإصدار 1) وزيادة رقم الإصدار.</summary>
internal static partial class PackFormat
{
    public const int SupportedFormat = 1;
    public const int MaxPackBytes = 5 * 1024 * 1024;

    private static readonly string[] RequiredProperties =
        ["format", "version", "createdAt", "minAppVersion", "rules", "recipes", "suspended"];

    private static readonly HashSet<string> AllowedProperties =
        new(RequiredProperties.Append("notes"), StringComparer.Ordinal);

    private static readonly JsonDocumentOptions StrictOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 64,
    };

    /// <summary>يتحقق من الحزمة ويعيد رقم إصدارها، أو يرمي PackSignerException برسالة واضحة.</summary>
    public static int Validate(ReadOnlySpan<byte> packJson) => Inspect(packJson).Version;

    /// <summary>يتحقق من الحزمة (ومن كل وصفة بمحلّل التطبيق نفسه) ويعيد رقم الإصدار وعدد الوصفات.</summary>
    public static PackInfo Inspect(ReadOnlySpan<byte> packJson)
    {
        if (packJson.IsEmpty)
        {
            throw new PackSignerException(Messages.PackEmpty);
        }

        if (packJson.Length > MaxPackBytes)
        {
            throw new PackSignerException(Messages.PackTooLarge);
        }

        // التوقيع على البايتات كما هي؛ وجود BOM يجعل المحللات المختلفة تختلف في قراءتها، فنرفضه.
        if (packJson.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            throw new PackSignerException(Messages.PackHasBom);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(packJson.ToArray(), StrictOptions);
        }
        catch (JsonException)
        {
            throw new PackSignerException(Messages.PackNotJson);
        }

        using (doc)
        {
            // الخصائص المكررة تجعل محللات مختلفة (C# وجافاسكربت) ترى قيماً مختلفة لنفس البايتات الموقّعة.
            if (HasDuplicateProperties(doc.RootElement))
            {
                throw new PackSignerException(Messages.PackDuplicateProperty);
            }

            return ValidateRoot(doc.RootElement);
        }
    }

    /// <summary>
    /// أمر recipes: يستبدل recipes في الحزمة بما في ملف التصدير من اللوحة، ويدمج suspendedRecipeIds في
    /// suspended.recipeIds بلا تكرار. كل وصفة تُفحص بـ RecipeParser(inPack: true) قبل الكتابة. لا يغيّر الإصدار.
    /// </summary>
    public static (byte[] Json, RecipesSummary Summary) ReplaceRecipes(ReadOnlySpan<byte> packJson, ReadOnlySpan<byte> exportJson)
    {
        Validate(packJson);

        var export = ParseExport(exportJson);
        var root = JsonNode.Parse(packJson.ToArray())!.AsObject();
        root["recipes"] = new JsonArray(export.Recipes.Select(r => (JsonNode?)r.DeepClone()).ToArray());

        var suspended = root["suspended"]!.AsObject();
        var existing = suspended["recipeIds"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        var added = 0;
        foreach (var id in export.SuspendedIds)
        {
            if (!existing.Contains(id, StringComparer.Ordinal))
            {
                existing.Add(id);
                added++;
            }
        }

        suspended["recipeIds"] = new JsonArray(existing.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());

        byte[] result = Serialize(root);
        Validate(result);

        var ids = export.Recipes.Select(r => r["id"]!.GetValue<string>()).ToList();
        var summary = new RecipesSummary(
            Total: export.Recipes.Count,
            Active: export.Recipes.Count(r => r["status"]!.GetValue<string>() == "Active"),
            Approved: export.Recipes.Count(r => r["status"]!.GetValue<string>() == "Approved"),
            SuspendedAdded: added,
            SuspendedTotal: existing.Count,
            AlsoSuspended: ids.Where(id => existing.Contains(id, StringComparer.Ordinal)).ToList());
        return (result, summary);
    }

    /// <summary>يزيد version بواحد ويضبط createdAt على الوقت الحالي، ويعيد الملف بتنسيق ثابت.</summary>
    public static (byte[] Json, int OldVersion, int NewVersion) Bump(ReadOnlySpan<byte> packJson, DateTimeOffset now)
    {
        int oldVersion = Validate(packJson);
        if (oldVersion == int.MaxValue)
        {
            throw new PackSignerException(Messages.PackVersionOverflow);
        }

        int newVersion = oldVersion + 1;
        var root = JsonNode.Parse(packJson.ToArray())!.AsObject();
        root["version"] = newVersion;
        root["createdAt"] = now.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

        byte[] result = Serialize(root);
        Validate(result);
        return (result, oldVersion, newVersion);
    }

    /// <summary>تنسيق ثابت: مسافتان، أسطر LF، ونص عربي مقروء بدل \uXXXX، وسطر أخير.</summary>
    private static byte[] Serialize(JsonNode root)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
        {
            Indented = true,
            IndentSize = 2,
            NewLine = "\n",
            // يُبقي النص العربي مقروءاً بدل \uXXXX، مع بقاء ترميز الأحرف الحساسة لـ HTML.
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        }))
        {
            root.WriteTo(writer);
        }

        buffer.WriteByte((byte)'\n');
        return buffer.ToArray();
    }

    private static PackInfo ValidateRoot(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new PackSignerException(Messages.PackNotObject);
        }

        foreach (var property in root.EnumerateObject())
        {
            if (!AllowedProperties.Contains(property.Name))
            {
                throw new PackSignerException(Messages.PackUnknownProperty(property.Name));
            }
        }

        foreach (string name in RequiredProperties)
        {
            if (!root.TryGetProperty(name, out _))
            {
                throw new PackSignerException(Messages.PackMissingProperty(name));
            }
        }

        var format = root.GetProperty("format");
        if (format.ValueKind != JsonValueKind.Number || !format.TryGetInt32(out int f) || f != SupportedFormat)
        {
            throw new PackSignerException(Messages.PackBadFormat);
        }

        var versionElement = root.GetProperty("version");
        if (versionElement.ValueKind != JsonValueKind.Number || !versionElement.TryGetInt32(out int version) || version < 1)
        {
            throw new PackSignerException(Messages.PackBadVersion);
        }

        var createdAt = root.GetProperty("createdAt");
        if (createdAt.ValueKind != JsonValueKind.String || !createdAt.TryGetDateTimeOffset(out _))
        {
            throw new PackSignerException(Messages.PackBadCreatedAt);
        }

        var minApp = root.GetProperty("minAppVersion");
        if (minApp.ValueKind != JsonValueKind.String || !IsVersionString(minApp.GetString()!))
        {
            throw new PackSignerException(Messages.PackBadMinAppVersion);
        }

        var rules = root.GetProperty("rules");
        if (rules.ValueKind != JsonValueKind.Array
            || rules.EnumerateArray().Any(r => r.ValueKind != JsonValueKind.Object))
        {
            throw new PackSignerException(Messages.PackBadRules);
        }

        var recipes = root.GetProperty("recipes");
        if (recipes.ValueKind != JsonValueKind.Array)
        {
            throw new PackSignerException(Messages.PackBadRecipes);
        }

        ValidateRecipes(recipes, Messages.PackBadRecipe, Messages.PackDuplicateRecipe);

        ValidateSuspended(root.GetProperty("suspended"));

        if (root.TryGetProperty("notes", out var notes)
            && notes.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
        {
            throw new PackSignerException(Messages.PackBadNotes);
        }

        return new PackInfo(version, recipes.GetArrayLength());
    }

    /// <summary>كل وصفة بمحلّل التطبيق نفسه (inPack: true)، والمعرّفات غير مكررة — كما سيرفضها الجهاز تماماً.</summary>
    private static void ValidateRecipes(JsonElement recipes, Func<int, RecipeRejectReason, string> bad, Func<string, string> duplicate)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        foreach (var element in recipes.EnumerateArray())
        {
            RecipeRejectReason reason = RecipeParser.TryParse(element, inPack: true, out var recipe);
            if (reason != RecipeRejectReason.None || recipe is null)
            {
                throw new PackSignerException(bad(index, reason == RecipeRejectReason.None ? RecipeRejectReason.Malformed : reason));
            }

            if (!ids.Add(recipe.Id))
            {
                throw new PackSignerException(duplicate(recipe.Id));
            }

            index++;
        }
    }

    /// <summary>ملف التصدير (العقد 4): كائن فيه recipes وsuspendedRecipeIds فقط.</summary>
    private static ExportContent ParseExport(ReadOnlySpan<byte> exportJson)
    {
        if (exportJson.IsEmpty || exportJson.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            throw new PackSignerException(Messages.ExportNotJson);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(exportJson.ToArray(), StrictOptions);
        }
        catch (JsonException)
        {
            throw new PackSignerException(Messages.ExportNotJson);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (HasDuplicateProperties(root))
            {
                throw new PackSignerException(Messages.ExportDuplicateProperty);
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new PackSignerException(Messages.ExportBadShape);
            }

            foreach (var property in root.EnumerateObject())
            {
                if (!property.NameEquals("recipes") && !property.NameEquals("suspendedRecipeIds"))
                {
                    throw new PackSignerException(Messages.ExportUnknownProperty(property.Name));
                }
            }

            if (!root.TryGetProperty("recipes", out var recipes) || recipes.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("suspendedRecipeIds", out var suspended) || suspended.ValueKind != JsonValueKind.Array)
            {
                throw new PackSignerException(Messages.ExportBadShape);
            }

            ValidateRecipes(recipes, Messages.ExportBadRecipe, Messages.ExportDuplicateRecipe);

            var suspendedIds = new List<string>();
            foreach (var id in suspended.EnumerateArray())
            {
                string? text = id.ValueKind == JsonValueKind.String ? id.GetString() : null;
                if (text is null || text.Length > RecipeParser.MaxIdLength || !RecipeIdShape().IsMatch(text))
                {
                    throw new PackSignerException(Messages.ExportBadSuspended);
                }

                if (!suspendedIds.Contains(text, StringComparer.Ordinal))
                {
                    suspendedIds.Add(text);
                }
            }

            var nodes = recipes.EnumerateArray().Select(r => JsonNode.Parse(r.GetRawText())!).ToList();
            return new ExportContent(nodes, suspendedIds);
        }
    }

    private static void ValidateSuspended(JsonElement suspended)
    {
        if (suspended.ValueKind != JsonValueKind.Object)
        {
            throw new PackSignerException(Messages.PackBadSuspended);
        }

        int count = 0;
        foreach (var property in suspended.EnumerateObject())
        {
            count++;
            bool known = property.NameEquals("brickIds") || property.NameEquals("recipeIds");
            if (!known || property.Value.ValueKind != JsonValueKind.Array
                || property.Value.EnumerateArray().Any(
                    id => id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString())))
            {
                throw new PackSignerException(Messages.PackBadSuspended);
            }
        }

        if (count != 2)
        {
            throw new PackSignerException(Messages.PackBadSuspended);
        }
    }

    /// <summary>رقم إصدار من 2 إلى 4 أجزاء رقمية فقط، مثل 0.1.0.</summary>
    private static bool IsVersionString(string value)
    {
        string[] parts = value.Split('.');
        return parts.Length is >= 2 and <= 4
            && parts.All(p => p.Length is > 0 and <= 9 && p.All(char.IsAsciiDigit));
    }

    [GeneratedRegex(@"\Arecipe(\.[a-z0-9_]+){2,4}\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex RecipeIdShape();

    private sealed record ExportContent(IReadOnlyList<JsonNode> Recipes, IReadOnlyList<string> SuspendedIds);

    private static bool HasDuplicateProperties(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    if (!seen.Add(property.Name) || HasDuplicateProperties(property.Value))
                    {
                        return true;
                    }
                }

                return false;
            case JsonValueKind.Array:
                return element.EnumerateArray().Any(HasDuplicateProperties);
            default:
                return false;
        }
    }
}
