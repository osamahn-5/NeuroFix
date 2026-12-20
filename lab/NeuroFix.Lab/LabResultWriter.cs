using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Lab;

/// <summary>قيم الفحوص في العقد 3.</summary>
public static class LabCheck
{
    public const string Pass = "pass";
    public const string Fail = "fail";
    public const string NotReversible = "not_reversible";
}

/// <summary>مفاتيح أسباب الفشل (العقد 3: <c>^lab\.[a-z_]{1,60}$</c>؛ لا نص حر أبداً).</summary>
public static class LabFailureKeys
{
    public const string InjectUnsupported = "lab.inject_unsupported";
    public const string NotDetected = "lab.not_detected";
    public const string CompileFailed = "lab.compile_failed";
    public const string ApplyFailed = "lab.apply_failed";
    public const string NotImproved = "lab.not_improved";
    public const string NotFixed = "lab.not_fixed";
    public const string RollbackFailed = "lab.rollback_failed";
    public const string ExpectedNotReversible = "lab.expected_not_reversible";
    public const string SideEffects = "lab.side_effects";
    public const string CleanupFailed = "lab.cleanup_failed";
    public const string Exception = "lab.exception";
}

/// <summary>ما حُسب من لبنات الوصفة (المستوى = أعلاها، والمدير إن احتاجته لبنة واحدة).</summary>
public sealed record LabComputed(string Level, bool RequiresAdmin, IReadOnlyList<string> BrickIds);

public sealed record LabChecks(string Detect, string Apply, string Verify, string Rollback, string SideEffects);

public sealed record LabMetric(string Key, double Before, double After, string Verdict);

/// <summary>نتيجة وصفة واحدة بشكل العقد 3 حرفياً.</summary>
public sealed record LabRecipeResult(
    string RecipeId,
    int Version,
    string Definition,
    string DefinitionSha256,
    LabComputed Computed,
    LabChecks Checks,
    LabMetric Metric,
    long DurationMs,
    string? FailureKey);

/// <summary>جسم <c>POST /lab/results</c> (العقد 3).</summary>
public sealed record LabResultDocument(int Format, string Image, string AppCommit, IReadOnlyList<LabRecipeResult> Results);

/// <summary>حكم النجاح كما يحسبه السيرفر (العقد 3).</summary>
public static class LabVerdict
{
    /// <summary>
    /// ناجح = كل الفحوص <c>pass</c>، و<c>rollback</c> = <c>not_reversible</c> مقبول فقط إن كانت السياسة <c>none</c>،
    /// والحكم <c>Improved</c>. أي حكم آخر (حتى <c>Inconclusive</c>) = فشل.
    /// </summary>
    public static bool IsPassed(LabRecipeResult result, RollbackPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(result);
        var c = result.Checks;
        var rollbackOk = c.Rollback == LabCheck.Pass
            || (c.Rollback == LabCheck.NotReversible && policy == RollbackPolicy.None);
        return c.Detect == LabCheck.Pass
            && c.Apply == LabCheck.Pass
            && c.Verify == LabCheck.Pass
            && rollbackOk
            && c.SideEffects == LabCheck.Pass
            && result.Metric.Verdict == "Improved";
    }
}

/// <summary>يكتب نتائج المختبر بصيغة العقد 3 بعد التحقق من كل حد فيه (لا يكتب شيئاً مخالفاً).</summary>
public static partial class LabResultWriter
{
    public const int MaxBodyBytes = 256 * 1024;
    public const int MaxDefinitionBytes = 32 * 1024;
    public const int MaxResults = 50;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
    };

    private static readonly string[] Levels = ["Safe", "Medium", "Sensitive"];
    private static readonly string[] Verdicts = ["Improved", "NoChange", "Worse", "Inconclusive"];

    [GeneratedRegex("\\Awindows-20(22|25)\\z")]
    internal static partial Regex ImageShape();

    [GeneratedRegex("\\A[0-9a-f]{40}\\z")]
    private static partial Regex CommitShape();

    [GeneratedRegex("\\A[0-9a-f]{64}\\z")]
    private static partial Regex Sha256Shape();

    [GeneratedRegex("\\Alab\\.[a-z_]{1,60}\\z")]
    private static partial Regex FailureKeyShape();

    [GeneratedRegex("\\Arecipe(\\.[a-z0-9_]+){2,4}\\z")]
    private static partial Regex RecipeIdShape();

    [GeneratedRegex("\\A[A-Za-z][A-Za-z0-9_.]{0,80}\\z")]
    private static partial Regex KeyShape();

    /// <summary>يحوّل المستند إلى بايتات UTF-8؛ يرمي <see cref="InvalidOperationException"/> إن خالف العقد.</summary>
    public static byte[] Serialize(LabResultDocument doc)
    {
        Validate(doc);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(doc, Options);
        return bytes.Length <= MaxBodyBytes ? bytes : throw new InvalidOperationException("lab.body_too_large");
    }

    public static void Validate(LabResultDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        Require(doc.Format == 1 && ImageShape().IsMatch(doc.Image) && CommitShape().IsMatch(doc.AppCommit));
        Require(doc.Results is { Count: >= 1 and <= MaxResults });
        foreach (var r in doc.Results)
        {
            Require(RecipeIdShape().IsMatch(r.RecipeId) && r.RecipeId.Length <= 80 && r.Version >= 1);
            Require(Encoding.UTF8.GetByteCount(r.Definition) <= MaxDefinitionBytes && Sha256Shape().IsMatch(r.DefinitionSha256));
            Require(Levels.Contains(r.Computed.Level) && r.Computed.BrickIds.All(b => KeyShape().IsMatch(b)));
            Require(IsCheck(r.Checks.Detect, false) && IsCheck(r.Checks.Apply, false) && IsCheck(r.Checks.Verify, false)
                && IsCheck(r.Checks.Rollback, true) && IsCheck(r.Checks.SideEffects, false));
            Require(KeyShape().IsMatch(r.Metric.Key) && Verdicts.Contains(r.Metric.Verdict)
                && double.IsFinite(r.Metric.Before) && double.IsFinite(r.Metric.After));
            Require(r.DurationMs >= 0 && (r.FailureKey is null || FailureKeyShape().IsMatch(r.FailureKey)));
        }
    }

    public static async Task WriteAsync(string path, LabResultDocument doc, CancellationToken ct) =>
        await File.WriteAllBytesAsync(path, Serialize(doc), ct).ConfigureAwait(false);

    private static bool IsCheck(string value, bool allowNotReversible) =>
        value is LabCheck.Pass or LabCheck.Fail || (allowNotReversible && value == LabCheck.NotReversible);

    private static void Require(bool ok)
    {
        if (!ok)
        {
            throw new InvalidOperationException("lab.result_contract_violation");
        }
    }
}
