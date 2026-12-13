using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Execution;
using NeuroFix.Cloud;
using NeuroFix.Core.Fixes;
using NeuroFix.Core.Knowledge;
using NeuroFix.Core.Measurement;
using NeuroFix.Data;
using NeuroFix.Presentation;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Composition;

/// <summary>كل ما يحتاجه المحرك (يُستبدل بوهميات في الاختبار).</summary>
/// <param name="Registry">كل لبنات الأداء (العادية + المدير): للتشخيص والتحقق من الخطة. التنفيذ المحلي يستخدم العادية فقط.</param>
public sealed record EngineDependencies(
    IScanner Scanner,
    IReadOnlyList<DiagnosisRule> Rules,
    IFixRegistry Registry,
    IAuditLog AuditLog,
    IElevationLauncher Launcher,
    IReadOnlyList<IMetricSampler> Samplers,
    TimeProvider Time,
    TimeSpan SampleGap,
    EngineText Text)
{
    /// <summary>مصدر القواعد الحية (حزمة المعرفة). إن وُجد يتقدّم على <see cref="Rules"/> الثابتة.</summary>
    public Func<IReadOnlyList<DiagnosisRule>>? RulesProvider { get; init; }

    /// <summary>قائمة الإيقاف (الحزمة + السيرفر). تُفحص قبل المدقق وقبل أي تنفيذ.</summary>
    public ISuspensionSource? Suspensions { get; init; }

    /// <summary>
    /// معرّف الوصفة التي أنتجت الخطة (null = خطة من التشخيص لا من وصفة). وصفة موقوفة في
    /// <see cref="Suspensions"/> ترفض الخطة كاملة تماماً كاللبنة الموقوفة.
    /// </summary>
    public Func<FixPlan, string?>? RecipeIdOf { get; init; }

    /// <summary>يُستدعى بعد كل خطة منفّذة فعلاً (للقياس المجهول بموافقة). لا يُستدعى للتجربة الجافة.</summary>
    public Action<PlanReport>? OnPlanFinished { get; init; }

    /// <summary>كائن يملكه المحرك ويحرّره معه (مثل مزامنة المعرفة).</summary>
    public IDisposable? Owned { get; init; }
}

/// <summary>
/// المصدر الحقيقي للواجهة: فحص ← قواعد ← أسباب ← خطة ← تنفيذ (محلي للخطوات العادية،
/// والمساعد بصلاحيات مدير لخطوات المدير في دفعة واحدة) ← قياس قبل/بعد ← سجل.
/// </summary>
public sealed class EngineDataSource : IAppDataSource, IEngineActions, IDisposable
{
    /// <summary>خطوات المدير تُسجَّل بمعرّف خطة منفصل حتى لا يحاول التراجع المحلي لمسها.</summary>
    public const string AdminPlanSuffix = "-admin";

    private const int LogLimit = 200;
    private const int ChangesShown = 3;
    private const int MaxArgsJsonLength = 4096;
    private const int MaxSnapshotLength = 16 * 1024;
    private const int MaxNameDisplayLength = 100;
    private const double BytesPerMb = 1024d * 1024d;
    private const string NotMeasured = "—";

    private readonly EngineDependencies _deps;
    private readonly EngineText _text;
    private readonly IFixRegistry _localRegistry;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile ScanState? _scan;

    public EngineDataSource(EngineDependencies deps)
    {
        ArgumentNullException.ThrowIfNull(deps);
        _deps = deps;
        _text = deps.Text;

        // التطبيق العادي لا يعرف لبنات المدير أصلاً: حتى لو تسللت خطوة مدير لخطة محلية تُرفض.
        _localRegistry = new FixRegistry(deps.Registry.All.Where(b => !b.RequiresAdmin));
    }

    /// <summary>
    /// التركيب الإنتاجي: الفاحص الحقيقي، القواعد من حزمة المعرفة الموقّعة (أو المضمّنة)، الإيقاف،
    /// لبنات الأداء، SQLite، وUAC. <paramref name="consent"/> هو نفس كائن صفحة الإعدادات.
    /// </summary>
    public static EngineDataSource CreateDefault(Func<string, string?> lookup, IConsentStore consent)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentNullException.ThrowIfNull(consent);
        var dataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            "NeuroFix");
        var sync = CloudSetup.CreateSync(dataDir, consent);
        sync.StartBackground();
        return new EngineDataSource(new EngineDependencies(
            new PerformanceScanner(),
            sync.Rules,
            new FixRegistry(PerformanceFixCatalog.CreateAll()),
            new SqliteAuditLog(Path.Combine(dataDir, "neurofix.db")),
            new UacElevationLauncher(),
            [new FreeDiskSampler(), new UsedMemorySampler()],
            TimeProvider.System,
            TimeSpan.FromSeconds(1),
            new EngineText(lookup))
        {
            RulesProvider = () => sync.Rules,
            Suspensions = sync,
            OnPlanFinished = report => _ = sync.ReportAsync(report, CancellationToken.None),
            Owned = sync,
        });
    }

    public void Dispose()
    {
        _gate.Dispose();
        _deps.Owned?.Dispose();
    }

    public void InvalidateScan() => _scan = null;

    public async Task<HomeModel> GetHomeAsync(CancellationToken ct)
    {
        var scan = await EnsureScanAsync(ct).ConfigureAwait(false);
        var band = BandOf(scan.Health.Band);
        var safeFixes = BuildIssues(scan).Count(i => i.Level == LevelTone.Safe);
        var health = new HealthModel(
            scan.Health.Score,
            band.Key,
            band.Tone,
            scan.Health.Issues,
            scan.Health.Critical,
            safeFixes,
            scan.At);
        var top = scan.Causes.Count > 0 ? ToCauseModel(scan.Causes[0], scan.Evidence) : null;
        var changes = await RecentChangesAsync(ct).ConfigureAwait(false);
        return new HomeModel(health, top, top is null ? null : "Performance", changes);
    }

    public async Task<PerformanceModel> GetPerformanceAsync(CancellationToken ct)
    {
        var scan = await EnsureScanAsync(ct).ConfigureAwait(false);
        var issues = BuildIssues(scan);
        var causes = scan.Causes.Select(c => ToCauseModel(c, scan.Evidence)).ToList();
        return new PerformanceModel(BuildMetrics(scan.Evidence), causes, issues, issues.Count(i => i.Level == LevelTone.Safe));
    }

    public async Task<PlanModel> GetProposedPlanAsync(CancellationToken ct)
    {
        var scan = await EnsureScanAsync(ct).ConfigureAwait(false);
        var plan = scan.Plan;
        if (plan.Steps.Count == 0)
        {
            return new PlanModel(_text.Get(EngineKeys.PlanEmpty), _text.Get(EngineKeys.PlanEmptySubtitle), LevelTone.Safe, [], false);
        }

        var steps = plan.Steps
            .Select((s, i) => new PlanStepModel(i + 1, StepTitle(s.BrickId, s.Args), StepDetail(s.BrickId), LevelOf(s.BrickId), IsAdmin(s.BrickId)))
            .ToList();
        var level = steps.Max(s => s.Level);
        return new PlanModel(
            _text.Get(EngineKeys.PlanTitle),
            _text.Fmt(EngineKeys.PlanSubtitle, Digits(steps.Count)),
            level,
            steps,
            steps.Exists(s => s.RequiresAdmin));
    }

    public async Task<ResultModel> ExecuteProposedPlanAsync(bool dryRun, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var scan = _scan ?? await ScanCoreAsync(ct).ConfigureAwait(false);
            _scan = scan;
            var plan = scan.Plan;
            if (plan.Steps.Count == 0)
            {
                return new ResultModel(_text.Get(EngineKeys.ResultNothingTitle), _text.Get(EngineKeys.ResultNothingSubtitle), [], []);
            }

            if (dryRun)
            {
                // التجربة الجافة لا تنفّذ ولا تقيس ولا تكتب في السجل: تعرض الخطة كما هي فقط.
                return DryRunResult(scan);
            }

            // قائمة الإيقاف (الحالية لحظة التنفيذ) قبل أي خطوة: لبنة موقوفة واحدة = رفض الخطة كاملة.
            if (IsSuspended(plan))
            {
                _scan = null;
                return await RejectSuspendedAsync(plan).ConfigureAwait(false);
            }

            var result = await RunPlanAsync(plan, scan, ct).ConfigureAwait(false);

            // الجهاز تغيّر: الفحص التالي يجب أن يكون جديداً (وخطة جديدة بمعرّف جديد).
            _scan = null;
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<LogRowModel>> GetLogAsync(string filterKey, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filterKey);
        Func<AuditOutcome, bool>? filter = filterKey switch
        {
            "all" => _ => true,
            "ok" => o => o == AuditOutcome.Applied,
            "rolled_back" => o => o == AuditOutcome.RolledBack,
            "rejected" => o => o == AuditOutcome.Rejected,
            _ => null,
        };
        if (filter is null)
        {
            return [];
        }

        var entries = await _deps.AuditLog.RecentAsync(LogLimit, ct).ConfigureAwait(false);
        var undonePlans = entries
            .Where(e => e.Outcome == AuditOutcome.RolledBack)
            .Select(e => e.PlanId)
            .ToHashSet(StringComparer.Ordinal);
        return entries.Where(e => filter(e.Outcome)).Select(e => ToLogRow(e, undonePlans)).ToList();
    }

    public async Task<bool> UndoPlanAsync(string planId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(planId);

        // خطوات المدير لا يُتراجع عنها من التطبيق في هذه المرحلة.
        if (planId.Length == 0 || planId.EndsWith(AdminPlanSuffix, StringComparison.Ordinal))
        {
            return false;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var executor = new PlanExecutor(_localRegistry, _deps.AuditLog, _deps.Time);
            var result = await executor.RollbackAsync(planId, ct).ConfigureAwait(false);
            _scan = null;
            return result.Succeeded;
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---------- الفحص ----------

    private async Task<ScanState> EnsureScanAsync(CancellationToken ct)
    {
        if (_scan is { } cached)
        {
            return cached;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_scan is { } again)
            {
                return again;
            }

            var fresh = await ScanCoreAsync(ct).ConfigureAwait(false);
            _scan = fresh;
            return fresh;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ScanState> ScanCoreAsync(CancellationToken ct)
    {
        var evidence = await _deps.Scanner.ScanAsync(ScanDepth.Deep, ct).ConfigureAwait(false);
        var rules = _deps.RulesProvider?.Invoke() ?? _deps.Rules;
        var causes = RuleEngine.Evaluate(evidence, rules, _deps.Registry);
        var health = HealthCalculator.Compute(causes);
        var plan = PlanBuilder.Build("p" + Guid.NewGuid().ToString("N"), causes, evidence, _deps.Registry);

        // الإيقاف يُفحص قبل المدقق: خطة فيها لبنة موقوفة تبقى معروضة لكنها تُرفض كاملة عند التنفيذ.
        if (plan.Steps.Count > 0 && !IsSuspended(plan) && !FixPlanValidator.Validate(plan, _deps.Registry).IsValid)
        {
            // لا يُفترض أن يحدث (كل خطوة فُحصت عند البناء)، لكن أي شك = لا خطة.
            plan = plan with { Steps = [] };
        }

        return new ScanState(_deps.Time.GetLocalNow(), evidence, causes, health, plan);
    }

    // ---------- التنفيذ ----------

    /// <summary>هل في الخطة لبنة موقوفة، أو هل أنتجتها وصفة موقوفة؟</summary>
    private bool IsSuspended(FixPlan plan)
    {
        var current = _deps.Suspensions?.Current;
        if (current is null)
        {
            return false;
        }

        if (current.RecipeIds.Count > 0
            && _deps.RecipeIdOf?.Invoke(plan) is { } recipeId
            && current.RecipeIds.Contains(recipeId, StringComparer.Ordinal))
        {
            return true;
        }

        return current.BrickIds.Count > 0
            && plan.Steps.Any(s => current.BrickIds.Contains(s.BrickId, StringComparer.Ordinal));
    }

    private async Task<ResultModel> RejectSuspendedAsync(FixPlan plan)
    {
        var outcomes = new StepOutcome[plan.Steps.Count];
        Array.Fill(outcomes, new StepOutcome(AuditOutcome.Rejected, SuspensionKeys.SuspendedBrick));
        foreach (var step in plan.Steps)
        {
            await _deps.AuditLog.AppendAsync(
                new AuditEntry(0, _deps.Time.GetUtcNow(), plan.Id, step.BrickId, JsonSerializer.Serialize(step.Args), AuditOutcome.Rejected, SuspensionKeys.SuspendedBrick, null),
                CancellationToken.None).ConfigureAwait(false);
        }

        return BuildResult(plan, outcomes, new Dictionary<string, Comparison>(StringComparer.Ordinal), autoRolledBack: false);
    }

    private async Task<ResultModel> RunPlanAsync(FixPlan plan, ScanState scan, CancellationToken ct)
    {
        var count = plan.Steps.Count;
        var outcomes = new StepOutcome[count];
        Array.Fill(outcomes, new StepOutcome(AuditOutcome.Skipped, ExecutionKeys.SkippedAfterFailure));

        var localIdx = new List<int>();
        var adminIdx = new List<int>();
        for (var i = 0; i < count; i++)
        {
            (IsAdmin(plan.Steps[i].BrickId) ? adminIdx : localIdx).Add(i);
        }

        var before = await SampleAllAsync(ct).ConfigureAwait(false);

        // 1) الخطوات العادية محلياً عبر PlanExecutor (لقطة ← تطبيق ← تراجع عكسي عند الفشل).
        var executor = new PlanExecutor(_localRegistry, _deps.AuditLog, _deps.Time);
        var localOk = true;
        if (localIdx.Count > 0)
        {
            var localPlan = new FixPlan(plan.Id, localIdx.Select(i => plan.Steps[i]).ToList(), plan.ReasonKey);
            var local = await executor.ExecuteAsync(localPlan, ct).ConfigureAwait(false);
            if (local.RejectKey is not null)
            {
                localOk = false;
                foreach (var i in localIdx)
                {
                    outcomes[i] = new StepOutcome(AuditOutcome.Rejected, local.RejectKey);
                }
            }
            else
            {
                localOk = local.Succeeded;
                foreach (var s in local.Steps)
                {
                    if (s.StepIndex >= 0 && s.StepIndex < localIdx.Count)
                    {
                        outcomes[localIdx[s.StepIndex]] = new StepOutcome(s.Outcome, s.MessageKey);
                    }
                }
            }
        }

        // 2) خطوات المدير كلها في دفعة واحدة (نافذة UAC واحدة). إن فشلت المحلية لا نكمل.
        if (adminIdx.Count > 0)
        {
            var adminPlan = new FixPlan(plan.Id + AdminPlanSuffix, adminIdx.Select(i => plan.Steps[i]).ToList(), plan.ReasonKey);
            var snapshots = new string?[adminIdx.Count];
            if (localOk)
            {
                var request = new ElevationRequest(ElevationEnvelope.CurrentVersion, adminPlan, Guid.NewGuid().ToString("N"));
                var launch = await _deps.Launcher.RunAsync(request, ct).ConfigureAwait(false);
                ApplyElevation(launch, adminPlan, adminIdx, outcomes, snapshots);
            }

            await LogAdminStepsAsync(adminPlan, adminIdx, outcomes, snapshots).ConfigureAwait(false);
        }

        // 3) القياس بعد، والمقارنة بالوسيط.
        var after = await SampleAllAsync(ct).ConfigureAwait(false);
        var comparisons = new Dictionary<string, Comparison>(StringComparer.Ordinal);
        foreach (var sampler in _deps.Samplers)
        {
            var key = sampler.Metric.Key;
            if (before.TryGetValue(key, out var b) && after.TryGetValue(key, out var a))
            {
                comparisons[key] = BeforeAfter.Compare(sampler.Metric, b, a);
            }
        }

        // 4) ساء الوضع بوضوح (3 قياسات فوق العتبة)؟ نتراجع تلقائياً عن الخطوات المحلية القابلة للتراجع.
        var autoRolledBack = false;
        var anyLocalReversible = localIdx.Exists(i => outcomes[i].Outcome == AuditOutcome.Applied && IsReversible(plan.Steps[i].BrickId));
        if (anyLocalReversible && comparisons.Values.Any(c => c.Verdict == Verdict.Worse))
        {
            var rollback = await executor.RollbackAsync(plan.Id, CancellationToken.None).ConfigureAwait(false);
            if (rollback.RolledBack)
            {
                autoRolledBack = true;
                foreach (var i in localIdx.Where(i => outcomes[i].Outcome == AuditOutcome.Applied && IsReversible(plan.Steps[i].BrickId)))
                {
                    outcomes[i] = outcomes[i] with { Outcome = AuditOutcome.RolledBack };
                }
            }
        }

        NotifyPlanFinished(plan, scan, outcomes, comparisons, autoRolledBack);
        return BuildResult(plan, outcomes, comparisons, autoRolledBack);
    }

    /// <summary>ملخّص للقياس المجهول: معرّفات وأرقام مقيسة فقط. فشل المستمع لا يمس النتيجة.</summary>
    private void NotifyPlanFinished(FixPlan plan, ScanState scan, StepOutcome[] outcomes, Dictionary<string, Comparison> comparisons, bool autoRolledBack)
    {
        if (_deps.OnPlanFinished is not { } notify)
        {
            return;
        }

        var report = new PlanReport(
            scan.Causes.Select(c => c.Id).ToList(),
            plan.Steps.Select(s => s.BrickId).ToList(),
            comparisons.Values.ToList(),
            outcomes.Count(o => o.Outcome == AuditOutcome.Applied),
            autoRolledBack);
        try
        {
            notify(report);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException)
        {
            // القياس اختياري ولا يؤثر على نتيجة الخطة.
        }
    }

    /// <summary>الرد يأتي من ملف في مجلد يملكه المستخدم: يُعامل كبيانات غير موثوقة (مفاتيح آمنة فقط، ومعرّف اللبنة من خطتنا).</summary>
    private static void ApplyElevation(ElevationLaunchResult launch, FixPlan adminPlan, List<int> adminIdx, StepOutcome[] outcomes, string?[] snapshots)
    {
        if (launch.Status == ElevationLaunchStatus.Cancelled)
        {
            foreach (var i in adminIdx)
            {
                outcomes[i] = new StepOutcome(AuditOutcome.Skipped, ElevationKeys.Cancelled);
            }

            return;
        }

        if (launch.Status != ElevationLaunchStatus.Completed || launch.Response is null)
        {
            var key = SafeKey(launch.ErrorKey ?? ElevationKeys.NoResponse);
            foreach (var i in adminIdx)
            {
                outcomes[i] = new StepOutcome(AuditOutcome.Failed, key);
            }

            return;
        }

        var response = launch.Response;
        if (!response.Accepted)
        {
            var key = SafeKey(response.RejectKey ?? ElevationKeys.BadResponse);
            foreach (var i in adminIdx)
            {
                outcomes[i] = new StepOutcome(AuditOutcome.Rejected, key);
            }

            return;
        }

        foreach (var s in response.Steps)
        {
            if (s.StepIndex < 0 || s.StepIndex >= adminIdx.Count
                || !string.Equals(s.BrickId, adminPlan.Steps[s.StepIndex].BrickId, StringComparison.Ordinal))
            {
                continue;
            }

            outcomes[adminIdx[s.StepIndex]] = new StepOutcome(s.Outcome, SafeKey(s.MessageKey));
            snapshots[s.StepIndex] = s.Outcome == AuditOutcome.Applied && s.SnapshotJson is { Length: <= MaxSnapshotLength }
                ? s.SnapshotJson
                : null;
        }
    }

    private async Task LogAdminStepsAsync(FixPlan adminPlan, List<int> adminIdx, StepOutcome[] outcomes, string?[] snapshots)
    {
        for (var j = 0; j < adminIdx.Count; j++)
        {
            var step = adminPlan.Steps[j];
            var outcome = outcomes[adminIdx[j]];
            var entry = new AuditEntry(
                0,
                _deps.Time.GetUtcNow(),
                adminPlan.Id,
                step.BrickId,
                JsonSerializer.Serialize(step.Args),
                outcome.Outcome,
                outcome.Key,
                snapshots[j]);
            await _deps.AuditLog.AppendAsync(entry, CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task<Dictionary<string, IReadOnlyList<double>>> SampleAllAsync(CancellationToken ct)
    {
        var tasks = _deps.Samplers.Select(async s =>
        {
            try
            {
                var values = await BeforeAfter.SampleAsync(s, BeforeAfter.Samples, _deps.SampleGap, _deps.Time, ct).ConfigureAwait(false);
                return (s.Metric.Key, Values: (IReadOnlyList<double>?)values);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                // مقياس تعذّرت قراءته: لا نعرض له رقماً (لا أرقام غير مقاسة).
                return (s.Metric.Key, Values: (IReadOnlyList<double>?)null);
            }
        }).ToList();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        var map = new Dictionary<string, IReadOnlyList<double>>(StringComparer.Ordinal);
        foreach (var (key, values) in results)
        {
            if (values is not null)
            {
                map[key] = values;
            }
        }

        return map;
    }

    // ---------- تحويل إلى نماذج العرض ----------

    private ResultModel BuildResult(FixPlan plan, StepOutcome[] outcomes, Dictionary<string, Comparison> comparisons, bool autoRolledBack)
    {
        var count = plan.Steps.Count;
        var applied = outcomes.Count(o => o.Outcome == AuditOutcome.Applied);
        var titleKey = autoRolledBack ? EngineKeys.ResultAutoRolledBack
            : applied == count ? EngineKeys.ResultOk
            : applied > 0 ? EngineKeys.ResultPartial
            : EngineKeys.ResultNone;

        ResultMetricModel[] metrics =
        [
            MeasuredMetric(EngineKeys.ResultFreeSpace, comparisons.GetValueOrDefault(MetricKeys.FreeDiskMb)),
            MeasuredMetric(EngineKeys.ResultUsedMemory, comparisons.GetValueOrDefault(MetricKeys.UsedMemoryMb)),
            new(EngineKeys.MetricBoot, NotMeasured, null, true, _text.Get(EngineKeys.CaptionBootLater)),
        ];

        var steps = new List<ResultStepModel>(count);
        for (var i = 0; i < count; i++)
        {
            var step = plan.Steps[i];
            var ok = outcomes[i].Outcome == AuditOutcome.Applied;
            var title = StepTitle(step.BrickId, step.Args);
            var text = ok ? title : _text.Fmt(EngineKeys.StepWithOutcome, title, MessageText(outcomes[i].Key));
            var reversible = ok && IsReversible(step.BrickId);
            var admin = IsAdmin(step.BrickId);
            steps.Add(new ResultStepModel(text, reversible && !admin) { Succeeded = ok, UndoNeedsAdmin = reversible && admin });
        }

        return new ResultModel(_text.Get(titleKey), _text.Fmt(EngineKeys.ResultSubtitle, Digits(applied), Digits(count)), metrics, steps)
        {
            PlanId = plan.Id,
        };
    }

    private ResultMetricModel MeasuredMetric(string titleKey, Comparison? c)
    {
        if (c is null)
        {
            return new ResultMetricModel(titleKey, NotMeasured, null, true, _text.Get(EngineKeys.VerdictInconclusive));
        }

        var delta = SignedSize(c.After - c.Before);
        var caption = _text.Fmt(EngineKeys.CaptionMeasured, delta, VerdictText(c.Verdict));
        return new ResultMetricModel(titleKey, SizeMb(c.Before), SizeMb(c.After), false, caption);
    }

    private ResultModel DryRunResult(ScanState scan)
    {
        var disk = SystemVolume(scan.Evidence);
        var freeMb = disk is null ? null : Num(disk, "freeMb");
        var memory = First(scan.Evidence, "perf.memory");
        var usedMb = memory is null ? null : Num(memory, "usedMb");
        var dryCaption = _text.Get(EngineKeys.CaptionDryRun);
        ResultMetricModel[] metrics =
        [
            new(EngineKeys.ResultFreeSpace, freeMb is { } f ? SizeMb(f) : NotMeasured, null, true, dryCaption),
            new(EngineKeys.ResultUsedMemory, usedMb is { } u ? SizeMb(u) : NotMeasured, null, true, dryCaption),
            new(EngineKeys.MetricBoot, NotMeasured, null, true, _text.Get(EngineKeys.CaptionBootLater)),
        ];
        var steps = scan.Plan.Steps
            .Select(s => new ResultStepModel(StepTitle(s.BrickId, s.Args), IsReversible(s.BrickId) && !IsAdmin(s.BrickId)))
            .ToList();
        return new ResultModel(
            _text.Get(EngineKeys.ResultDryTitle),
            _text.Fmt(EngineKeys.ResultDrySubtitle, Digits(steps.Count)),
            metrics,
            steps);
    }

    private List<MetricModel> BuildMetrics(IReadOnlyList<Evidence> evidence)
    {
        var metrics = new List<MetricModel>(4);
        if (First(evidence, "perf.cpu") is { } cpu && Num(cpu, "usagePercent") is { } cpuPct)
        {
            metrics.Add(new MetricModel(EngineKeys.MetricCpu, Format.Percent(cpuPct / 100), cpuPct / 100, ToneOfPercent(cpuPct), _text.Get(EngineKeys.CaptionCpuAvg)));
        }

        if (First(evidence, "perf.memory") is { } mem && Num(mem, "usedPercent") is { } memPct)
        {
            var caption = Num(mem, "usedMb") is { } used && Num(mem, "totalMb") is { } total
                ? _text.Fmt(EngineKeys.CaptionMemoryOf, SizeMb(used), SizeMb(total))
                : string.Empty;
            metrics.Add(new MetricModel(EngineKeys.MetricMemory, Format.Percent(memPct / 100), memPct / 100, ToneOfPercent(memPct), caption));
        }

        if (SystemVolume(evidence) is { } disk && Num(disk, "usedPercent") is { } diskPct)
        {
            var caption = Num(disk, "freeMb") is { } free && Num(disk, "totalMb") is { } total
                ? _text.Fmt(EngineKeys.CaptionDiskFree, SizeMb(free), SizeMb(total))
                : string.Empty;
            metrics.Add(new MetricModel(EngineKeys.MetricDisk, Format.Percent(diskPct / 100), diskPct / 100, ToneOfPercent(diskPct), caption));
        }

        // زمن الإقلاع لا يُقاس في هذه المرحلة: نعرض «بانتظار القياس» بلا رقم.
        metrics.Add(new MetricModel(EngineKeys.MetricBoot, _text.Get(EngineKeys.ResultPending), 0, Tone.Neutral, _text.Get(EngineKeys.CaptionBootLater)));
        return metrics;
    }

    private List<IssueModel> BuildIssues(ScanState scan)
    {
        var issues = new List<IssueModel>(3);
        var steps = scan.Plan.Steps;

        var cleanScopes = steps
            .Where(s => s.BrickId is PerformanceBrickIds.CleanTemp or PerformanceBrickIds.CleanSystemTemp)
            .Select(s => s.Args.TryGetValue("scope", out var scope) ? (scope == "user" ? "user_temp" : scope) : string.Empty)
            .ToHashSet(StringComparer.Ordinal);
        if (cleanScopes.Count > 0)
        {
            double bytes = 0;
            foreach (var e in scan.Evidence.Where(e => e.Kind == "temp.size"))
            {
                if (e.Data.TryGetValue("scope", out var scope) && cleanScopes.Contains(scope) && Num(e, "bytes") is { } b)
                {
                    bytes += b;
                }
            }

            issues.Add(new IssueModel(LevelTone.Safe, _text.Fmt(EngineKeys.IssueTemp, Format.Size((long)bytes)), EngineKeys.ActionClean));
        }

        var startup = steps.Count(s => s.BrickId is PerformanceBrickIds.DisableStartup or PerformanceBrickIds.DisableStartupMachine);
        if (startup > 0)
        {
            issues.Add(new IssueModel(LevelTone.Safe, _text.Fmt(EngineKeys.IssueStartup, Digits(startup)), EngineKeys.ActionDisable));
        }

        if (steps.Any(s => s.BrickId == PerformanceBrickIds.SetPowerPlan))
        {
            issues.Add(new IssueModel(LevelOf(PerformanceBrickIds.SetPowerPlan), _text.Get(EngineKeys.IssuePowerSaver), EngineKeys.ActionChange));
        }

        return issues;
    }

    private CauseModel ToCauseModel(Cause cause, IReadOnlyList<Evidence> evidence)
    {
        var level = cause.SuggestedBrickIds.Count == 0 ? LevelTone.Safe : cause.SuggestedBrickIds.Max(LevelOf);
        var action = _text.Find(EngineKeys.CauseActionKey(cause.Id)) ?? _text.Get(EngineKeys.CauseActionGeneric);
        var ifFixed = cause.SuggestedBrickIds.Count > 0 ? _text.Find(EngineKeys.CauseIfFixedKey(cause.Id)) : null;
        var impact = ImpactOf(cause.Impact);
        return new CauseModel(CauseTitle(cause, evidence), cause.Confidence, impact.Key, impact.Tone, level, action, ifFixed);
    }

    private string CauseTitle(Cause cause, IReadOnlyList<Evidence> evidence)
    {
        switch (cause.Id)
        {
            case "perf.disk_full" when SystemVolume(evidence) is { } disk:
                var drive = disk.Data.TryGetValue("drive", out var d) ? Clip(d) : string.Empty;
                return _text.Fmt(cause.TitleKey, drive, Format.Percent((Num(disk, "usedPercent") ?? 0) / 100));
            case "perf.startup_heavy" when First(evidence, "startup.items") is { } items:
                return _text.Fmt(cause.TitleKey, Digits((int)(Num(items, "count") ?? 0)), Digits((int)(Num(items, "nonEssentialCount") ?? 0)));
            case "perf.memory_pressure" when First(evidence, "perf.memory") is { } mem:
                return _text.Fmt(cause.TitleKey, Format.Percent((Num(mem, "usedPercent") ?? 0) / 100));
            case "perf.temp_large":
                var bytes = evidence.Where(e => e.Kind == "temp.size").Sum(e => Num(e, "bytes") ?? 0);
                return _text.Fmt(cause.TitleKey, Format.Size((long)bytes));
            default:
                return _text.Get(cause.TitleKey);
        }
    }

    private LogRowModel ToLogRow(AuditEntry e, HashSet<string> undonePlans)
    {
        var admin = IsAdmin(e.BrickId) || e.PlanId.EndsWith(AdminPlanSuffix, StringComparison.Ordinal);
        var undoable = e.Outcome == AuditOutcome.Applied && IsReversible(e.BrickId) && !undonePlans.Contains(e.PlanId);
        var outcome = OutcomeOf(e.Outcome);
        return new LogRowModel(
            e.At.ToLocalTime(),
            StepTitle(e.BrickId, ParseArgs(e.ArgsJson)),
            MessageText(e.ReasonKey),
            outcome.Key,
            outcome.Tone,
            undoable && !admin)
        {
            PlanId = e.PlanId,
            UndoNeedsAdmin = undoable && admin,
        };
    }

    private async Task<IReadOnlyList<ChangeModel>> RecentChangesAsync(CancellationToken ct)
    {
        try
        {
            var now = _deps.Time.GetUtcNow();
            var entries = await _deps.AuditLog.RecentAsync(LogLimit, ct).ConfigureAwait(false);
            return entries
                .Where(e => e.Outcome == AuditOutcome.Applied)
                .Take(ChangesShown)
                .Select(e => new ChangeModel(Format.Relative(e.At, now), StepTitle(e.BrickId, ParseArgs(e.ArgsJson))))
                .ToList();
        }
        catch (Exception ex) when (ex is DbException or IOException or UnauthorizedAccessException)
        {
            // تعذّر قراءة السجل لا يمنع عرض الصفحة الرئيسية.
            return [];
        }
    }

    // ---------- نصوص الخطوات والرسائل ----------

    private string StepTitle(string brickId, IReadOnlyDictionary<string, string> args)
    {
        args.TryGetValue("scope", out var scope);
        args.TryGetValue("name", out var name);
        args.TryGetValue("scheme", out var scheme);
        return brickId switch
        {
            PerformanceBrickIds.CleanTemp => _text.Get(EngineKeys.StepCleanTemp),
            PerformanceBrickIds.CleanSystemTemp => _text.Get(scope == "update_cache" ? EngineKeys.StepCleanUpdateCache : EngineKeys.StepCleanWindowsTemp),
            PerformanceBrickIds.DisableStartup or PerformanceBrickIds.DisableStartupMachine => _text.Fmt(EngineKeys.StepDisableStartup, Clip(name ?? "?")),
            PerformanceBrickIds.SetPowerPlan => _text.Get(scheme == "high_performance" ? EngineKeys.StepPowerHigh : EngineKeys.StepPowerBalanced),
            "" => _text.Get(EngineKeys.StepPlanRejected),
            _ => _text.Fmt(EngineKeys.StepUnknown, Clip(brickId)),
        };
    }

    private string StepDetail(string brickId) => brickId switch
    {
        PerformanceBrickIds.CleanTemp or PerformanceBrickIds.CleanSystemTemp => _text.Get(EngineKeys.StepDetailClean),
        PerformanceBrickIds.DisableStartup or PerformanceBrickIds.DisableStartupMachine => _text.Get(EngineKeys.StepDetailStartup),
        PerformanceBrickIds.SetPowerPlan => _text.Get(EngineKeys.StepDetailPower),
        _ => string.Empty,
    };

    private string MessageText(string key) =>
        _text.Find(EngineText.MessageResourceKey(key ?? string.Empty)) ?? _text.Fmt(EngineKeys.MsgGeneric, Clip(key ?? string.Empty));

    private string VerdictText(Verdict v) => _text.Get(v switch
    {
        Verdict.Improved => EngineKeys.VerdictImproved,
        Verdict.NoChange => EngineKeys.VerdictNoChange,
        Verdict.Worse => EngineKeys.VerdictWorse,
        _ => EngineKeys.VerdictInconclusive,
    });

    // ---------- معلومات اللبنات ----------

    private bool IsAdmin(string brickId) => _deps.Registry.TryGet(brickId, out var b) && b.RequiresAdmin;

    // التنظيف حذف نهائي (fix.not_reversible)؛ باقي لبنات الأداء تحفظ لقطة وتتراجع.
    private bool IsReversible(string brickId) =>
        brickId is not (PerformanceBrickIds.CleanTemp or PerformanceBrickIds.CleanSystemTemp)
        && _deps.Registry.TryGet(brickId, out _);

    private LevelTone LevelOf(string brickId) =>
        _deps.Registry.TryGet(brickId, out var b)
            ? b.Level switch
            {
                FixLevel.Safe => LevelTone.Safe,
                FixLevel.Medium => LevelTone.Medium,
                _ => LevelTone.Sensitive,
            }
            : LevelTone.Sensitive;

    // ---------- أدوات ----------

    private static Dictionary<string, string> ParseArgs(string? json)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxArgsJsonLength)
        {
            return new Dictionary<string, string>();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>();
        }
    }

    private static string SafeKey(string? key) =>
        ElevationEnvelope.IsSafeToken(key, 128) ? key! : ElevationKeys.BadResponse;

    private static string Clip(string value) =>
        value.Length <= MaxNameDisplayLength ? value : value[..MaxNameDisplayLength];

    private static string Digits(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string SizeMb(double mb) => Format.Size((long)Math.Round(mb * BytesPerMb));

    private static string SignedSize(double deltaMb)
    {
        var text = SizeMb(Math.Abs(deltaMb));
        return deltaMb >= 0 ? "+" + text : "-" + text;
    }

    private static Evidence? First(IReadOnlyList<Evidence> evidence, string kind) =>
        evidence.FirstOrDefault(e => e is not null && string.Equals(e.Kind, kind, StringComparison.Ordinal));

    private static Evidence? SystemVolume(IReadOnlyList<Evidence> evidence)
    {
        Evidence? first = null;
        foreach (var e in evidence)
        {
            if (e is null || !string.Equals(e.Kind, "disk.volume", StringComparison.Ordinal))
            {
                continue;
            }

            first ??= e;
            if (e.Data.TryGetValue("isSystem", out var sys) && string.Equals(sys, "true", StringComparison.Ordinal))
            {
                return e;
            }
        }

        return first;
    }

    private static double? Num(Evidence e, string field) =>
        e.Data is not null
        && e.Data.TryGetValue(field, out var raw)
        && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
        && double.IsFinite(v)
            ? v
            : null;

    private static Tone ToneOfPercent(double percent) => percent switch
    {
        < 70 => Tone.Good,
        < 90 => Tone.Warning,
        _ => Tone.Danger,
    };

    private static (string Key, Tone Tone) BandOf(HealthBand band) => band switch
    {
        HealthBand.Excellent => ("Band_Excellent", Tone.Good),
        HealthBand.Good => ("Band_Good", Tone.Good),
        HealthBand.NeedsAttention => ("Band_Fair", Tone.Warning),
        _ => ("Band_Poor", Tone.Danger),
    };

    private static (string Key, Tone Tone) ImpactOf(Severity s) => s switch
    {
        Severity.Critical => (EngineKeys.ImpactCritical, Tone.Danger),
        Severity.High => (EngineKeys.ImpactHigh, Tone.Danger),
        Severity.Medium => (EngineKeys.ImpactMedium, Tone.Warning),
        _ => (EngineKeys.ImpactLow, Tone.Neutral),
    };

    private static (string Key, Tone Tone) OutcomeOf(AuditOutcome o) => o switch
    {
        AuditOutcome.Applied => (EngineKeys.OutcomeOk, Tone.Good),
        AuditOutcome.RolledBack => (EngineKeys.OutcomeRolledBack, Tone.Neutral),
        AuditOutcome.Rejected => (EngineKeys.OutcomeRejected, Tone.Danger),
        AuditOutcome.Failed => (EngineKeys.OutcomeFailed, Tone.Danger),
        _ => (EngineKeys.OutcomeSkipped, Tone.Neutral),
    };

    private sealed record ScanState(
        DateTimeOffset At,
        IReadOnlyList<Evidence> Evidence,
        IReadOnlyList<Cause> Causes,
        HealthScore Health,
        FixPlan Plan);

    private readonly record struct StepOutcome(AuditOutcome Outcome, string Key);
}
