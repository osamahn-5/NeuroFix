using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Unicode;

namespace NeuroFix.PackSigner;

/// <summary>التحقق من صيغة pack.json (العقد 1، الإصدار 1) وزيادة رقم الإصدار.</summary>
internal static class PackFormat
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
    public static int Validate(ReadOnlySpan<byte> packJson)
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
        byte[] result = buffer.ToArray();
        Validate(result);
        return (result, oldVersion, newVersion);
    }

    private static int ValidateRoot(JsonElement root)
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

        if (root.GetProperty("recipes").ValueKind != JsonValueKind.Array)
        {
            throw new PackSignerException(Messages.PackBadRecipes);
        }

        ValidateSuspended(root.GetProperty("suspended"));

        if (root.TryGetProperty("notes", out var notes)
            && notes.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
        {
            throw new PackSignerException(Messages.PackBadNotes);
        }

        return version;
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
