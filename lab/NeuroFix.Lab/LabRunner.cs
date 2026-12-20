using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Measurement;
using NeuroFix.Lab.Scenarios;

namespace NeuroFix.Lab;

/// <summary>ملف وصفة من <c>lab/recipes</c>: النص كما هو، وبصمته (SHA-256 على بايتات UTF-8)، والوصفة المحلّلة.</summary>
public sealed record LabRecipeFile(string Definition, string DefinitionSha256, Recipe Recipe);

/// <summary>يقرأ وصفات المختبر من القرص ويحلّلها بمحلّل التطبيق نفسه (<c>inPack: false</c>).</summary>
public static class LabRecipeLoader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public static IReadOnlyList<LabRecipeFile> LoadAll(string directory)
    {
        var files = Directory.GetFiles(directory, "*.json").Order(StringComparer.Ordinal).ToList();
        return [.. files.Select(Load)];
    }

    /// <summary>
    /// البصمة على بايتات الملف الخام كما هي (السيرفر يعيد حسابها على بايتات UTF-8 لنص <c>definition</c>):
    /// لذلك يُرفض ملف فيه BOM أو بايتات UTF-8 غير صالحة، ويُتحقق أن النص المرفوع يعود إلى البايتات نفسها حرفياً
    /// (لا إعادة تسلسل للوصفة أبداً). <c>.gitattributes</c> يمنع تحويل الأسطر على ويندوز.
    /// </summary>
    public static LabRecipeFile Load(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            throw new InvalidOperationException("lab.recipe_bom");
        }

        var text = StrictUtf8.GetString(bytes);
        if (!StrictUtf8.GetBytes(text).AsSpan().SequenceEqual(bytes))
        {
            throw new InvalidOperationException("lab.recipe_not_byte_identical");
        }

        var file = Parse(text, Path.GetFileNameWithoutExtension(path));
        var rawSha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return string.Equals(file.DefinitionSha256, rawSha, StringComparison.Ordinal)
            ? file
            : throw new InvalidOperationException("lab.recipe_not_byte_identical");
    }

    /// <summary>يرمي إن رُفضت الوصفة أو لم يطابق معرّفها اسم ملفها.</summary>
    public static LabRecipeFile Parse(string text, string expectedId)
    {
        ArgumentNullException.ThrowIfNull(text);
        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        using var doc = JsonDocument.Parse(text);
        var reason = RecipeParser.TryParse(doc.RootElement, inPack: false, out var recipe);
        if (reason != RecipeRejectReason.None || recipe is null || !string.Equals(recipe.Id, expectedId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("lab.recipe_rejected");
        }

        return new LabRecipeFile(text, sha, recipe);
    }
}

/// <summary>
/// يشغّل وصفة واحدة على سيناريوها: حقن ← اكتشاف ← تحويل ← تنفيذ وقياس ← تحقق ← تراجع مُتحقَّق منه ← آثار جانبية،
/// و<see cref="ILabScenario.CleanupAsync"/> دائماً في <c>finally</c> مهما حدث.
/// </summary>
public sealed class LabRunner
{
    private readonly ILabEngine _engine;

    public LabRunner(ILabEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        _engine = engine;
    }

    public async Task<LabRecipeResult> RunAsync(LabRecipeFile file, ILabScenario scenario, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(scenario);

        var recipe = file.Recipe;
        var sw = Stopwatch.StartNew();
        string detect = LabCheck.Fail, apply = LabCheck.Fail, verify = LabCheck.Fail, rollback = LabCheck.Fail, sideEffects = LabCheck.Fail;
        var metric = new LabMetric(recipe.Verify.Metric, 0, 0, nameof(Verdict.Inconclusive));
        string? failure = null;
        LabComputed computed;
        try
        {
            computed = _engine.Compute(recipe);
        }
#pragma warning disable CA1031 // أي خطأ = نتيجة فاشلة تُرفع، لا انهيار للمختبر كله.
        catch (Exception)
#pragma warning restore CA1031
        {
            computed = new LabComputed(nameof(FixLevel.Safe), false, []);
            failure = LabFailureKeys.Exception;
        }

        try
        {
            if (failure is null)
            {
                try
                {
                    await scenario.InjectAsync(ct).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // تعذّر الحقن على هذه الصورة = فشل صريح، لا تخطٍّ.
                catch (Exception)
#pragma warning restore CA1031
                {
                    failure = LabFailureKeys.InjectUnsupported;
                }
            }

            if (failure is null)
            {
                (detect, apply, verify, rollback, sideEffects, metric, failure) =
                    await RunInjectedAsync(recipe, scenario, metric, ct).ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031 // أي استثناء أثناء التشغيل = فشل الوصفة، والتنظيف يجري في finally.
        catch (Exception)
#pragma warning restore CA1031
        {
            failure ??= LabFailureKeys.Exception;
        }
        finally
        {
            try
            {
                await scenario.CleanupAsync(CancellationToken.None).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // فشل التنظيف يُفشل النتيجة ولا يُخفى.
            catch (Exception)
#pragma warning restore CA1031
            {
                sideEffects = LabCheck.Fail;
                failure ??= LabFailureKeys.CleanupFailed;
            }
        }

        var result = new LabRecipeResult(
            recipe.Id,
            recipe.Version,
            file.Definition,
            file.DefinitionSha256,
            computed,
            new LabChecks(detect, apply, verify, rollback, sideEffects),
            metric,
            sw.ElapsedMilliseconds,
            failure);

        // دفاع أخير: نتيجة لا تحقق حكم النجاح يجب أن تحمل مفتاح فشل.
        return LabVerdict.IsPassed(result, recipe.RollbackPolicy) || result.FailureKey is not null
            ? result
            : result with { FailureKey = LabFailureKeys.NotImproved };
    }

    private async Task<(string Detect, string Apply, string Verify, string Rollback, string SideEffects, LabMetric Metric, string? Failure)>
        RunInjectedAsync(Recipe recipe, ILabScenario scenario, LabMetric metric, CancellationToken ct)
    {
        string apply = LabCheck.Fail, verify = LabCheck.Fail, rollback = LabCheck.Fail;

        var evidence = await _engine.ScanAsync(ct).ConfigureAwait(false);
        if (!_engine.Detects(recipe, evidence))
        {
            return (LabCheck.Fail, apply, verify, rollback, LabCheck.Fail, metric, LabFailureKeys.NotDetected);
        }

        var compiled = _engine.Compile(recipe, evidence, "lab-" + recipe.Id + "-" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture));
        if (compiled is null)
        {
            return (LabCheck.Pass, apply, verify, rollback, LabCheck.Fail, metric, LabFailureKeys.CompileFailed);
        }

        var run = await _engine.RunAsync(compiled, ct).ConfigureAwait(false);
        metric = ToMetric(recipe, run.Comparison);
        if (!run.Execution.Succeeded)
        {
            return (LabCheck.Pass, apply, verify, rollback, LabCheck.Fail, metric, LabFailureKeys.ApplyFailed);
        }

        apply = LabCheck.Pass;
        string? failure = null;
        var improved = run.Outcome == RecipeOutcome.Improved && run.Comparison?.Verdict == Verdict.Improved;
        var fixedOk = await scenario.VerifyFixedAsync(ct).ConfigureAwait(false);
        if (improved && fixedOk)
        {
            verify = LabCheck.Pass;
        }
        else
        {
            failure = improved ? LabFailureKeys.NotFixed : LabFailureKeys.NotImproved;
        }

        // التراجع يُختبر دائماً بعد النجاح (حتى لو فشل التحقق، ليُترك الجهاز بحالة معروفة).
        var rb = await _engine.RollbackAsync(run, ct).ConfigureAwait(false);
        if (recipe.RollbackPolicy == RollbackPolicy.None)
        {
            var allNotReversible = rb.Execution.Steps.Count > 0
                && rb.Execution.Steps.All(s => string.Equals(s.MessageKey, ExecutionKeys.NotReversible, StringComparison.Ordinal));
            rollback = allNotReversible ? LabCheck.NotReversible : LabCheck.Fail;
            failure ??= allNotReversible ? null : LabFailureKeys.ExpectedNotReversible;
        }
        else
        {
            var restored = rb.Execution.Succeeded && rb.Execution.RolledBack
                && await scenario.VerifyRolledBackAsync(ct).ConfigureAwait(false);
            rollback = restored ? LabCheck.Pass : LabCheck.Fail;
            failure ??= restored ? null : LabFailureKeys.RollbackFailed;
        }

        var clean = await scenario.SideEffectsCleanAsync(ct).ConfigureAwait(false);
        failure ??= clean ? null : LabFailureKeys.SideEffects;
        return (LabCheck.Pass, apply, verify, rollback, clean ? LabCheck.Pass : LabCheck.Fail, metric, failure);
    }

    private static LabMetric ToMetric(Recipe recipe, Comparison? c) =>
        c is null
            ? new LabMetric(recipe.Verify.Metric, 0, 0, nameof(Verdict.Inconclusive))
            : new LabMetric(
                recipe.Verify.Metric,
                double.IsFinite(c.Before) ? c.Before : 0,
                double.IsFinite(c.After) ? c.After : 0,
                Enum.GetName(c.Verdict) ?? nameof(Verdict.Inconclusive));
}
