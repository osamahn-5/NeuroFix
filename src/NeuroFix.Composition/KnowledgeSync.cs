using System.Runtime.InteropServices;
using System.Text.Json;
using NeuroFix.Cloud;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Knowledge;
using NeuroFix.Core.Measurement;

namespace NeuroFix.Composition;

/// <summary>مفاتيح رسائل الإيقاف.</summary>
public static class SuspensionKeys
{
    /// <summary>الخطة تحوي لبنة موقوفة من لوحة المطوّر أو من حزمة المعرفة؛ رُفضت كاملة قبل أي تنفيذ.</summary>
    public const string SuspendedBrick = "plan.suspended_brick";
}

/// <summary>ملخّص خطة منفّذة يُبنى منه القياس المجهول (معرّفات وأرقام مقيسة فقط).</summary>
/// <param name="CauseIds">معرّفات الأسباب (قواعد التشخيص) التي أنتجت الخطة.</param>
/// <param name="BrickIds">معرّفات اللبنات في الخطة (من المكتبة المغلقة).</param>
/// <param name="Comparisons">المقاييس قبل/بعد التي قيست فعلاً؛ لا قياس = لا حدث.</param>
/// <param name="Applied">عدد الخطوات المطبّقة.</param>
/// <param name="AutoRolledBack">هل تراجعنا تلقائياً لأن الوضع ساء؟</param>
public sealed record PlanReport(
    IReadOnlyList<string> CauseIds,
    IReadOnlyList<string> BrickIds,
    IReadOnlyList<Comparison> Comparisons,
    int Applied,
    bool AutoRolledBack)
{
    /// <summary>معرّف الوصفة التي أنتجت الخطة (null = لا وصفة).</summary>
    public string? RecipeId { get; init; }

    /// <summary>إصدار الوصفة (مع <see cref="RecipeId"/> فقط).</summary>
    public int? RecipeVersion { get; init; }
}

/// <summary>
/// يربط المعرفة الموقّعة والسحابة بالمحرك (Task F):
/// <list type="bullet">
/// <item>القواعد من <see cref="KnowledgeStore.Current"/> (حزمة موقّعة مثبّتة، أو المضمّنة عند أي فشل).</item>
/// <item>الإيقاف = اتحاد <c>pack.suspended</c> وأعلام السيرفر (<see cref="CachedFlags"/>).
/// ملف الأعلام على القرص غير موقّع، لذا لا يُستخدم منه إلا قوائم الإيقاف (إضافةً فقط):
/// لا يرفع إيقافاً موقّعاً ولا يفعّل شيئاً (الأعلام المنطقية و<c>minAppVersion</c> لا تُقرأ هنا).</item>
/// <item>تحديث الحزمة والأعلام عند البدء وكل ساعة: طلبات GET لا تحمل أي بيانات من الجهاز، فلا تحتاج موافقة (خطة م2).</item>
/// <item>القياس المجهول فقط إن كانت الموافقة مفعّلة؛ بدونها لا تسجيل تثبيت ولا أي إرسال.</item>
/// </list>
/// لا يرمي استثناءً للواجهة: كل فشل يُسجَّل محلياً ويبقى التطبيق على ما لديه.
/// </summary>
public sealed class KnowledgeSync : ISuspensionSource, IDisposable
{
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);

    private const int MaxCauseIdsInSignature = 8;

    private readonly KnowledgeStore _store;
    private readonly ICloudClient? _client;
    private readonly CachedFlags? _flags;
    private readonly IConsentStore _consent;
    private readonly InstallIdentity? _identity;
    private readonly string _appVersion;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    /// <param name="store">مخزن الحزم على القرص (يتحقق من التوقيع دائماً).</param>
    /// <param name="client">عميل السحابة، أو null إن لم يُضبط عنوان السيرفر (التطبيق يعمل بلا شبكة).</param>
    /// <param name="flags">الأعلام المخزّنة مؤقتاً (null مع client = null).</param>
    /// <param name="consent">موافقة المستخدم على القياس (نفس الكائن الذي تعدّله صفحة الإعدادات).</param>
    /// <param name="cloudStateDirectory">مجلد هوية التثبيت (نفس مجلد العميل).</param>
    /// <param name="appVersion">إصدار التطبيق.</param>
    public KnowledgeSync(
        KnowledgeStore store,
        ICloudClient? client,
        CachedFlags? flags,
        IConsentStore consent,
        string? cloudStateDirectory,
        string appVersion,
        TimeProvider? time = null,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(consent);
        ArgumentNullException.ThrowIfNull(appVersion);
        _store = store;
        _client = client;
        _flags = flags;
        _consent = consent;
        _identity = string.IsNullOrWhiteSpace(cloudStateDirectory) ? null : new InstallIdentity(cloudStateDirectory);
        _appVersion = appVersion;
        _time = time ?? TimeProvider.System;
        _log = log ?? (_ => { });
    }

    /// <summary>قواعد التشخيص الفعّالة الآن.</summary>
    public IReadOnlyList<DiagnosisRule> Rules => _store.Current.Rules;

    /// <summary>الوصفات الفعّالة الآن (من الحزمة الموقّعة أو المضمّنة).</summary>
    public IReadOnlyList<Recipe> Recipes => _store.Current.Recipes;

    /// <summary>هوية التثبيت إن سُجّل الجهاز (لا تُنشأ إلا بموافقة القياس)، وإلا null.</summary>
    public string? InstallId => _identity?.Load()?.InstallId;

    /// <summary>إصدار الحزمة الفعّالة.</summary>
    public int PackVersion => _store.Current.Version;

    /// <summary>اتحاد إيقاف الحزمة وإيقاف السيرفر (آخر قيمة معروفة، حتى بعد إعادة التشغيل).</summary>
    public Suspensions Current
    {
        get
        {
            var pack = _store.Current.Suspended;
            var remote = _flags?.Current;
            if (remote is null)
            {
                return pack;
            }

            return new Suspensions(
                pack.BrickIds.Concat(remote.SuspendedBrickIds).Distinct(StringComparer.Ordinal).ToList(),
                pack.RecipeIds.Concat(remote.SuspendedRecipeIds).Distinct(StringComparer.Ordinal).ToList());
        }
    }

    /// <summary>دورة تحديث واحدة: الأعلام، ثم حزمة أحدث إن وُجدت (تُثبَّت فقط بعد التحقق من التوقيع).</summary>
    public async Task SyncOnceAsync(CancellationToken ct)
    {
        if (_client is null)
        {
            return;
        }

        try
        {
            if (_flags is not null)
            {
                await _flags.RefreshAsync(ct).ConfigureAwait(false);
            }

            var download = await _client.DownloadLatestPackAsync(_store.Current.Version, ct).ConfigureAwait(false);
            if (download is { } d)
            {
                var result = _store.TryInstall(d.Pack, d.Sig);
                _log(result.Ok ? $"pack: installed v{_store.Current.Version}" : $"pack: rejected {result.Reason}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or HttpRequestException)
        {
            _log($"sync: {ex.GetType().Name}");
        }
    }

    /// <summary>يبدأ التحديث في الخلفية: فوراً ثم كل ساعة. لا يفعل شيئاً بلا عميل سحابة.</summary>
    public void StartBackground()
    {
        if (_client is null || _loop is not null)
        {
            return;
        }

        var ct = _stop.Token;
        _loop = Task.Run(
            async () =>
            {
                using var timer = new PeriodicTimer(RefreshInterval, _time);
                try
                {
                    do
                    {
                        await SyncOnceAsync(ct).ConfigureAwait(false);
                    }
                    while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    // إيقاف عادي عند الإغلاق.
                }
            },
            ct);
    }

    /// <summary>يرسل القياس المجهول لخطة منفّذة — فقط إن كانت الموافقة مفعّلة. لا يرمي.</summary>
    /// <returns>true إن أُرسل شيء وقبله السيرفر.</returns>
    public async Task<bool> ReportAsync(PlanReport report, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(report);

        // الموافقة أولاً: بدونها لا تسجيل تثبيت ولا أي اتصال يحمل بيانات.
        if (!_consent.TelemetryEnabled || _client is null || _identity is null)
        {
            return false;
        }

        try
        {
            var events = BuildEvents(report, installId: null);
            if (events is null || events.Count == 0)
            {
                return false;
            }

            if (await _client.EnsureInstallTokenAsync(ct).ConfigureAwait(false) is null
                || _identity.Load() is not { } identity)
            {
                return false;
            }

            events = BuildEvents(report, identity.InstallId);
            return events is { Count: > 0 } && await _client.SendTelemetryAsync(events, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException or HttpRequestException)
        {
            _log($"telemetry: {ex.GetType().Name}");
            return false;
        }
    }

    /// <summary>
    /// يبني الأحداث عبر <see cref="TelemetrySanitizer"/> فقط (حدث لكل مقياس قيس فعلاً).
    /// installId = null يُستخدم لفحص مسبق بمعرّف مؤقت قبل أي اتصال.
    /// </summary>
    internal List<TelemetryEvent>? BuildEvents(PlanReport report, string? installId)
    {
        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => null,
        };
        if (arch is null || report.Comparisons.Count == 0 || report.BrickIds.Count == 0)
        {
            return null;
        }

        var signature = report.CauseIds.Count == 0
            ? "none"
            : string.Join('+', report.CauseIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Take(MaxCauseIdsInSignature));
        // العقد: الحدث يحمل إما معرّف وصفة وإصدارها، وإما قائمة لبنات — لا الاثنين.
        var bricks = report.RecipeId is not null
            ? new List<string>()
            : report.BrickIds.Distinct(StringComparer.Ordinal).Take(TelemetrySanitizer.MaxBricks).ToList();
        var id = installId ?? "00000000-0000-0000-0000-000000000000";
        var now = _time.GetUtcNow();
        var events = new List<TelemetryEvent>(report.Comparisons.Count);
        foreach (var c in report.Comparisons)
        {
            var e = TelemetrySanitizer.Build(
                id,
                _appVersion,
                _store.Current.Version,
                Environment.OSVersion.Version.Build,
                arch,
                HardwareClass.Unknown,
                signature,
                report.RecipeId,
                bricks,
                report.RecipeId is null ? null : report.RecipeVersion,
                c.Metric.Key,
                c.Before,
                c.After,
                OutcomeOf(report, c),
                now);
            if (e is not null)
            {
                events.Add(e);
            }
        }

        return events;
    }

    internal static TelemetryOutcome OutcomeOf(PlanReport report, Comparison c) =>
        report.AutoRolledBack ? TelemetryOutcome.RolledBack
        : report.Applied == 0 ? TelemetryOutcome.Failed
        : c.Verdict switch
        {
            Verdict.Improved => TelemetryOutcome.Improved,
            Verdict.NoChange => TelemetryOutcome.NoChange,
            Verdict.Worse => TelemetryOutcome.Worse,
            _ => TelemetryOutcome.Inconclusive,
        };

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // الحلقة تبتلع أخطاءها؛ لا شيء هنا.
        }

        _stop.Dispose();
        _flags?.Dispose();
    }
}
