using System.Text;
using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Elevated;

/// <summary>
/// قلب المساعد بصلاحيات مدير. لا يثق بمن استدعاه أبداً:
/// يفك الطلب بصرامة ← يعيد التحقق من الخطة كاملة ضد سجله الخاص ← يرفض أي خطوة لا تحتاج صلاحيات مدير
/// ← ينفّذ تسلسلياً (لقطة ← تطبيق) ← عند أي فشل يتراجع عن الخطوات السابقة بالترتيب العكسي.
/// كل شيء يُسجّل في سجل التدقيق.
/// </summary>
public sealed class ElevatedRunner
{
    private const int MaxLoggedIdLength = 128;

    private readonly IElevatedBrickCatalog _catalog;
    private readonly IAuditLog _log;
    private readonly TimeProvider _time;

    public ElevatedRunner(IElevatedBrickCatalog catalog, IAuditLog log, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(time);
        _catalog = catalog;
        _log = log;
        _time = time;
    }

    public async Task<ElevationResponse> RunAsync(string requestJson, CancellationToken ct)
    {
        // لا تنفيذ بلا سجل تدقيق.
        if (!await TryInitializeLogAsync(ct).ConfigureAwait(false))
        {
            return Rejected(string.Empty, ElevatedErrorKeys.AuditUnavailable);
        }

        if (requestJson is null)
        {
            return await RejectAsync(string.Empty, string.Empty, string.Empty, ElevatedErrorKeys.BadRequest).ConfigureAwait(false);
        }

        if (requestJson.Length > ElevationEnvelope.MaxBytes
            || Encoding.UTF8.GetByteCount(requestJson) > ElevationEnvelope.MaxBytes)
        {
            return await RejectAsync(string.Empty, string.Empty, string.Empty, ElevatedErrorKeys.TooLarge).ConfigureAwait(false);
        }

        var request = ElevationEnvelope.TryDeserialize(requestJson);
        if (request is null)
        {
            return await RejectAsync(string.Empty, string.Empty, string.Empty, ElevatedErrorKeys.BadRequest).ConfigureAwait(false);
        }

        var plan = request.Plan;
        var registry = _catalog.CreateRegistry()
            ?? throw new InvalidOperationException("Elevated brick catalog returned no registry.");

        // 1) إعادة التحقق الكامل ضد سجل المساعد نفسه (لا يُقبل أي حكم مسبق من المستدعي).
        var validation = FixPlanValidator.Validate(plan, registry);
        if (!validation.IsValid)
        {
            var key = validation.ErrorKey ?? FixErrorKeys.PlanUnknownBrick;
            var brickId = validation.StepIndex is int bad ? plan.Steps[bad].BrickId : string.Empty;
            return await RejectAsync(request.RequestId, plan.Id, brickId, key).ConfigureAwait(false);
        }

        // 2) المساعد لا ينفّذ إلا لبنات RequiresAdmin؛ غيرها مكانه التطبيق العادي.
        var bricks = new IFixBrick[plan.Steps.Count];
        for (var i = 0; i < bricks.Length; i++)
        {
            if (!registry.TryGet(plan.Steps[i].BrickId, out var brick))
            {
                return await RejectAsync(request.RequestId, plan.Id, plan.Steps[i].BrickId, FixErrorKeys.PlanUnknownBrick)
                    .ConfigureAwait(false);
            }

            if (!brick.RequiresAdmin)
            {
                return await RejectAsync(request.RequestId, plan.Id, brick.Id, ElevatedErrorKeys.NotAdminStep)
                    .ConfigureAwait(false);
            }

            bricks[i] = brick;
        }

        var steps = await ExecuteAsync(plan, bricks, ct).ConfigureAwait(false);
        return new ElevationResponse(request.RequestId, true, null, steps);
    }

    private async Task<IReadOnlyList<ElevationStepResult>> ExecuteAsync(
        FixPlan plan,
        IFixBrick[] bricks,
        CancellationToken ct)
    {
        var results = new List<ElevationStepResult>();
        var applied = new List<(int Index, IFixBrick Brick, Snapshot Snapshot)>();
        var failedAt = -1;

        for (var i = 0; i < bricks.Length; i++)
        {
            var brick = bricks[i];
            var args = plan.Steps[i].Args;
            var argsJson = SerializeArgs(args);

            var attempt = await TryApplyStepAsync(brick, args, ct).ConfigureAwait(false);
            if (attempt.Succeeded)
            {
                await AppendAsync(plan.Id, brick.Id, argsJson, AuditOutcome.Applied, attempt.MessageKey, attempt.SnapshotJson)
                    .ConfigureAwait(false);
                results.Add(new ElevationStepResult(i, brick.Id, AuditOutcome.Applied, attempt.MessageKey, attempt.SnapshotJson));
                applied.Add((i, brick, attempt.Snapshot!));
                continue;
            }

            await AppendAsync(plan.Id, brick.Id, argsJson, AuditOutcome.Failed, attempt.MessageKey, attempt.SnapshotJson)
                .ConfigureAwait(false);
            results.Add(new ElevationStepResult(i, brick.Id, AuditOutcome.Failed, attempt.MessageKey, null));
            failedAt = i;
            break;
        }

        if (failedAt < 0)
        {
            return results.AsReadOnly();
        }

        // 3) تراجع عن الخطوات الناجحة السابقة بالترتيب العكسي. لا يُلغى التراجع حتى لو أُلغيت العملية.
        for (var j = applied.Count - 1; j >= 0; j--)
        {
            var (index, brick, snapshot) = applied[j];
            var (outcome, key) = await TryRollbackAsync(brick, snapshot).ConfigureAwait(false);
            await AppendAsync(plan.Id, brick.Id, SerializeArgs(plan.Steps[index].Args), outcome, key, null)
                .ConfigureAwait(false);
            results.Add(new ElevationStepResult(index, brick.Id, outcome, key, null));
        }

        // 4) الخطوات بعد الفاشلة لا تُنفّذ أبداً.
        for (var k = failedAt + 1; k < bricks.Length; k++)
        {
            var brick = bricks[k];
            await AppendAsync(plan.Id, brick.Id, SerializeArgs(plan.Steps[k].Args), AuditOutcome.Skipped, ElevatedErrorKeys.StepNotRun, null)
                .ConfigureAwait(false);
            results.Add(new ElevationStepResult(k, brick.Id, AuditOutcome.Skipped, ElevatedErrorKeys.StepNotRun, null));
        }

        return results.AsReadOnly();
    }

#pragma warning disable CA1031 // أي استثناء من لبنة = فشل الخطوة؛ لا يجوز أن يترك المساعد الجهاز نصف معدّل.
    private static async Task<StepAttempt> TryApplyStepAsync(
        IFixBrick brick,
        IReadOnlyDictionary<string, string> args,
        CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return StepAttempt.Fail(ElevatedErrorKeys.StepNotRun, null, null);
        }

        Snapshot? snapshot;
        string? snapshotJson;
        try
        {
            snapshot = await brick.CaptureAsync(args, ct).ConfigureAwait(false);
            if (snapshot is null)
            {
                return StepAttempt.Fail(ElevatedErrorKeys.StepException, null, null);
            }

            snapshotJson = JsonSerializer.Serialize(snapshot);
        }
        catch (Exception)
        {
            return StepAttempt.Fail(ElevatedErrorKeys.StepException, null, null);
        }

        try
        {
            var outcome = await brick.ApplyAsync(args, ct).ConfigureAwait(false);
            if (outcome is null)
            {
                return StepAttempt.Fail(ElevatedErrorKeys.StepException, snapshot, snapshotJson);
            }

            var key = outcome.MessageKey ?? ElevatedErrorKeys.StepException;
            return outcome.Succeeded
                ? new StepAttempt(true, key, snapshot, snapshotJson)
                : StepAttempt.Fail(key, snapshot, snapshotJson);
        }
        catch (Exception)
        {
            return StepAttempt.Fail(ElevatedErrorKeys.StepException, snapshot, snapshotJson);
        }
    }

    private static async Task<(AuditOutcome Outcome, string Key)> TryRollbackAsync(IFixBrick brick, Snapshot snapshot)
    {
        try
        {
            var result = await brick.RollbackAsync(snapshot, CancellationToken.None).ConfigureAwait(false);
            if (result is null)
            {
                return (AuditOutcome.Failed, ElevatedErrorKeys.StepException);
            }

            var key = result.MessageKey ?? ElevatedErrorKeys.StepException;
            if (result.Succeeded)
            {
                return (AuditOutcome.RolledBack, key);
            }

            // لبنة لا تدعم التراجع (مثل حذف الملفات المؤقتة): تُسجّل «متخطاة» ولا تُعد فشلاً.
            return string.Equals(key, ElevatedErrorKeys.NotReversible, StringComparison.Ordinal)
                ? (AuditOutcome.Skipped, key)
                : (AuditOutcome.Failed, key);
        }
        catch (Exception)
        {
            return (AuditOutcome.Failed, ElevatedErrorKeys.StepException);
        }
    }

    private async Task<bool> TryInitializeLogAsync(CancellationToken ct)
    {
        try
        {
            await _log.InitializeAsync(ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // فشل الكتابة في السجل بعد بدء التنفيذ لا يوقف التراجع؛ الرد يحمل كل النتائج على أي حال.
    private async Task AppendAsync(
        string planId,
        string brickId,
        string argsJson,
        AuditOutcome outcome,
        string reasonKey,
        string? snapshotJson)
    {
        try
        {
            var entry = new AuditEntry(
                0,
                _time.GetUtcNow(),
                planId,
                Truncate(brickId),
                argsJson,
                outcome,
                reasonKey,
                snapshotJson);
            await _log.AppendAsync(entry, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // يُتجاهل عمداً: انظر التعليق أعلاه.
        }
    }
#pragma warning restore CA1031

    private async Task<ElevationResponse> RejectAsync(string requestId, string planId, string brickId, string key)
    {
        await AppendAsync(planId, brickId, "{}", AuditOutcome.Rejected, key, null).ConfigureAwait(false);
        return Rejected(requestId, key);
    }

    private static ElevationResponse Rejected(string requestId, string key) =>
        new(requestId, false, key, Array.Empty<ElevationStepResult>());

    private static string SerializeArgs(IReadOnlyDictionary<string, string> args) => JsonSerializer.Serialize(args);

    // المعرّف قد يأتي من طلب غير موثوق: يُخزّن كبيانات فقط وبطول محدود.
    private static string Truncate(string? value) =>
        value is null ? string.Empty : value.Length <= MaxLoggedIdLength ? value : value[..MaxLoggedIdLength];

    private sealed record StepAttempt(bool Succeeded, string MessageKey, Snapshot? Snapshot, string? SnapshotJson)
    {
        public static StepAttempt Fail(string key, Snapshot? snapshot, string? snapshotJson) =>
            new(false, key, snapshot, snapshotJson);
    }
}
