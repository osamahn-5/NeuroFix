using System.Text;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Elevated;

/// <summary>
/// قلب المساعد بصلاحيات مدير. لا يثق بمن استدعاه أبداً:
/// يفك الطلب بصرامة ← يعيد التحقق من الخطة كاملة ضد سجله الخاص ← يرفض أي خطوة لا تحتاج صلاحيات مدير
/// ← ينفّذ عبر <see cref="PlanExecutor"/> (لقطة ← تطبيق؛ عند أي فشل تراجع عكسي عن الخطوات السابقة).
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
        for (var i = 0; i < plan.Steps.Count; i++)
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
        }

        // 3) التنفيذ عبر PlanExecutor (يعيد التحقق مرة أخرى، ويتراجع عكسياً عند الفشل، ولا ينفّذ ما بعد الخطوة الفاشلة).
        var recorder = new RecordingAuditLog(_log);
        var executor = new PlanExecutor(registry, recorder, _time);
        var result = await executor.ExecuteAsync(plan, ct).ConfigureAwait(false);
        if (result.RejectKey is not null)
        {
            return Rejected(request.RequestId, result.RejectKey);
        }

        return new ElevationResponse(request.RequestId, true, null, ToStepResults(result, recorder.Entries));
    }

    // الحالة النهائية لكل خطوة؛ اللقطة تُرفق فقط للخطوات التي بقيت مطبّقة (ليتراجع عنها التطبيق لاحقاً).
    private static ElevationStepResult[] ToStepResults(PlanResult result, IReadOnlyList<AuditEntry> entries)
    {
        var appliedSnapshots = new Queue<AuditEntry>(entries.Where(e => e.Outcome == AuditOutcome.Applied));
        var steps = new ElevationStepResult[result.Steps.Count];
        for (var i = 0; i < steps.Length; i++)
        {
            var s = result.Steps[i];
            string? snapshotJson = null;
            if (s.Outcome == AuditOutcome.Applied
                && appliedSnapshots.TryDequeue(out var entry)
                && string.Equals(entry.BrickId, s.BrickId, StringComparison.Ordinal))
            {
                snapshotJson = entry.SnapshotJson;
            }

            steps[i] = new ElevationStepResult(s.StepIndex, s.BrickId, s.Outcome, s.MessageKey, snapshotJson);
        }

        return steps;
    }

#pragma warning disable CA1031 // سجل التدقيق لا يجوز أن يوقف التنفيذ أو التراجع في منتصفه.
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

    // فشل الكتابة في السجل لا يوقف شيئاً؛ الرد يحمل كل النتائج على أي حال.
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

    // المعرّف قد يأتي من طلب غير موثوق: يُخزّن كبيانات فقط وبطول محدود.
    private static string Truncate(string? value) =>
        value is null ? string.Empty : value.Length <= MaxLoggedIdLength ? value : value[..MaxLoggedIdLength];

    /// <summary>
    /// يمرّر الإدخالات للسجل الحقيقي ويحتفظ بنسخة لهذا التشغيل فقط (لإرفاق اللقطات في الرد).
    /// فشل السجل الحقيقي يُبتلع: لا يجوز أن يترك المساعد الجهاز نصف معدّل بسبب السجل.
    /// </summary>
    private sealed class RecordingAuditLog(IAuditLog inner) : IAuditLog
    {
        private readonly List<AuditEntry> _entries = [];

        public IReadOnlyList<AuditEntry> Entries => _entries;

        public Task InitializeAsync(CancellationToken ct) => Task.CompletedTask;

        public async Task<long> AppendAsync(AuditEntry entry, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(entry);
            var safe = entry with { BrickId = Truncate(entry.BrickId) };
            _entries.Add(safe);
#pragma warning disable CA1031 // انظر وصف الصنف.
            try
            {
                return await inner.AppendAsync(safe, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                return 0;
            }
#pragma warning restore CA1031
        }

        public Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct) => inner.RecentAsync(limit, ct);
    }
}
