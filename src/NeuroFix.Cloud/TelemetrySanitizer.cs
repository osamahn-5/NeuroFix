using System.Text.RegularExpressions;

namespace NeuroFix.Cloud;

/// <summary>
/// يبني حدث القياس المجهول من نتيجة خطة، ويرفض (null) أي قيمة لا تطابق الأنماط الصارمة:
/// لا مسارات، لا أسماء، لا نصوص حرة. المعرّفات أحرف إنجليزية صغيرة وأرقام و«_» و«.» فقط.
/// </summary>
public static partial class TelemetrySanitizer
{
    public const int MaxBricks = 16;

    private static readonly string[] AllowedArch = ["x64", "arm64", "x86"];

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{16,64}\z")]
    private static partial Regex InstallIdPattern();

    [GeneratedRegex(@"\A[0-9]{1,4}(\.[0-9]{1,4}){1,3}\z")]
    private static partial Regex VersionPattern();

    [GeneratedRegex(@"\A[a-z][a-z0-9_.]{0,63}\z")]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"\A[a-z][a-z0-9_.]{0,63}(\+[a-z][a-z0-9_.]{0,63}){0,7}\z")]
    private static partial Regex SignaturePattern();

    /// <returns>الحدث، أو null إن كان أي مدخل غير مطابق.</returns>
    public static TelemetryEvent? Build(
        string installId,
        string appVersion,
        int packVersion,
        int windowsBuild,
        string arch,
        HardwareClass hardwareClass,
        string problemSignature,
        string? recipeId,
        IReadOnlyList<string>? brickIds,
        int? recipeVersion,
        string metricKey,
        double before,
        double after,
        TelemetryOutcome outcome,
        DateTimeOffset at)
    {
        var bricks = brickIds ?? [];
        var hasRecipe = recipeId is not null;

        if (!Match(InstallIdPattern(), installId)
            || !Match(VersionPattern(), appVersion)
            || packVersion is < 0 or > 1_000_000
            || windowsBuild is < 1000 or > 999_999
            || !AllowedArch.Contains(arch, StringComparer.Ordinal)
            || !Enum.IsDefined(hardwareClass)
            || !Enum.IsDefined(outcome)
            || !MatchId(SignaturePattern(), problemSignature)
            || !MatchId(IdPattern(), metricKey)
            || (hasRecipe && !MatchId(IdPattern(), recipeId))
            || bricks.Count > MaxBricks
            || bricks.Any(b => !MatchId(IdPattern(), b))
            || (hasRecipe == (bricks.Count > 0))
            || (recipeVersion is not null && (!hasRecipe || recipeVersion is < 0 or > 1_000_000))
            || !IsFinite(before)
            || !IsFinite(after))
        {
            return null;
        }

        var day = DateOnly.FromDateTime(at.UtcDateTime);
        return new TelemetryEvent(
            installId, appVersion, packVersion, windowsBuild, arch, hardwareClass,
            problemSignature, recipeId, [.. bricks], recipeVersion, metricKey,
            before, after, outcome, day);
    }

    private static bool Match(Regex regex, string? value) => value is not null && regex.IsMatch(value);

    /// <summary>مطابقة النمط + رفض أي قيمة تحوي اسم مستخدم هذا الجهاز أو اسمه.</summary>
    private static bool MatchId(Regex regex, string? value) =>
        Match(regex, value) && !ContainsLocalName(value!);

    private static bool ContainsLocalName(string value)
    {
        foreach (var name in new[] { Environment.UserName, Environment.MachineName })
        {
            if (name.Length >= 3 && value.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFinite(double v) => double.IsFinite(v) && Math.Abs(v) <= 1e12;
}
