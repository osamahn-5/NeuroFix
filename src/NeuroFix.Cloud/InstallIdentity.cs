using System.Text.Json;
using System.Text.RegularExpressions;

namespace NeuroFix.Cloud;

/// <summary>هوية التثبيت المجهولة (معرّف عشوائي من السيرفر + رمز) المحفوظة محلياً في <c>install.json</c>.</summary>
public sealed partial class InstallIdentity
{
    private readonly string _path;

    public InstallIdentity(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _path = Path.Combine(directory, "install.json");
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{16,64}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9_.~+/=-]{16,512}\z")]
    private static partial Regex TokenPattern();

    public static bool IsValid(string? installId, string? token) =>
        installId is not null && token is not null && IdPattern().IsMatch(installId) && TokenPattern().IsMatch(token);

    /// <summary>القيمة المحفوظة أو null.</summary>
    public (string InstallId, string Token)? Load()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(_path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var id = root.TryGetProperty("installId", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            var token = root.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            return IsValid(id, token) ? (id!, token!) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public bool Save(string installId, string token)
    {
        if (!IsValid(installId, token))
        {
            return false;
        }

        try
        {
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["installId"] = installId,
                ["token"] = token,
            }));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Clear()
    {
        try
        {
            File.Delete(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // لا شيء نفعله؛ سيُعاد التسجيل لاحقاً.
        }
    }
}
