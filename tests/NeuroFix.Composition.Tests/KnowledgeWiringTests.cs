using System.Security.Cryptography;
using System.Text;
using NeuroFix.Cloud;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Knowledge;
using NeuroFix.Core.Measurement;
using NeuroFix.Sections.Performance.Fixes;
using static NeuroFix.Composition.Tests.TestEngine;

namespace NeuroFix.Composition.Tests;

/// <summary>عميل سحابة وهمي يعدّ كل استدعاء (لا شبكة).</summary>
public sealed class FakeCloudClient(string stateDirectory) : ICloudClient
{
    public List<string> Calls { get; } = [];

    public List<TelemetryEvent> Sent { get; } = [];

    public FlagsSnapshot? Flags { get; set; }

    public (byte[] Pack, string Sig)? Pack { get; set; }

    public Task<string?> EnsureInstallTokenAsync(CancellationToken ct)
    {
        Calls.Add("install");
        new InstallIdentity(stateDirectory).Save("0f8fad5b-d9cb-469f-a165-70867728950e", "dG9rZW4tZm9yLXRlc3RzLW9ubHktMTIzNDU2Nzg=");
        return Task.FromResult<string?>("dG9rZW4tZm9yLXRlc3RzLW9ubHktMTIzNDU2Nzg=");
    }

    public Task<FlagsSnapshot?> GetFlagsAsync(CancellationToken ct)
    {
        Calls.Add("flags");
        return Task.FromResult(Flags);
    }

    public Task<(byte[] Pack, string Sig)?> DownloadLatestPackAsync(int installedVersion, CancellationToken ct)
    {
        Calls.Add("pack:" + installedVersion);
        return Task.FromResult(Pack);
    }

    public Task<bool> SendTelemetryAsync(IReadOnlyList<TelemetryEvent> events, CancellationToken ct)
    {
        Calls.Add("telemetry");
        Sent.AddRange(events);
        return Task.FromResult(true);
    }
}

public sealed class MemoryConsent(bool enabled) : IConsentStore
{
    public bool TelemetryEnabled { get; set; } = enabled;
}

public sealed class FixedSuspensions(params string[] brickIds) : ISuspensionSource
{
    /// <summary>قابلة للتغيير: لمحاكاة إيقاف يصل بين الفحص والتنفيذ.</summary>
    public Suspensions Current { get; set; } = new(brickIds, []);
}

public sealed class KnowledgeWiringTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nf-wiring-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _calls = [];
    private readonly InMemoryAuditLog _log = new();

    public KnowledgeWiringTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static List<Evidence> SaverAndDisk() => [SystemDisk(95), Power("PowerSaver")];

    private static EngineDependencies Deps(IReadOnlyList<Evidence> evidence, IFixRegistry registry, IAuditLog log, params IMetricSampler[] samplers) =>
        TestEngine.Deps(evidence, registry, log, new FakeLauncher(), samplers);

    private KnowledgeSync Sync(FakeCloudClient client, bool consent, IReadOnlyList<TrustedKey>? keys = null)
    {
        var store = new KnowledgeStore(Path.Combine(_dir, "knowledge"), keys ?? [], "0.1.0");
        var flags = new CachedFlags(client, _dir);
        return new KnowledgeSync(store, client, flags, new MemoryConsent(consent), _dir, "0.1.0");
    }

    [Fact]
    public async Task Engine_takes_rules_from_live_provider()
    {
        using var engine = new EngineDataSource(Deps(SaverAndDisk(), Registry(_calls), _log) with { RulesProvider = () => [] });

        var plan = await engine.GetProposedPlanAsync(CancellationToken.None);

        Assert.Empty(plan.Steps);
    }

    [Fact]
    public void Production_sync_uses_baseline_pack_rules_without_network()
    {
        // بلا عنوان سيرفر: لا عميل ولا شبكة، والقواعد من الحزمة المضمّنة (= ملف القواعد القديم).
        using var sync = CloudSetup.CreateSync(_dir, new MemoryConsent(true));

        Assert.Equal(BaselinePack.Load().Rules.Select(r => r.Id), sync.Rules.Select(r => r.Id));
        // قواعد الأداء القديمة أولاً وبترتيبها، تليها قواعد الإصلاحات الشائعة.
        Assert.Equal(Rules().Select(r => r.Id), sync.Rules.Take(Rules().Count).Select(r => r.Id));
    }

    [Fact]
    public void Cloud_setup_requires_https_and_disables_redirects()
    {
        Assert.Throws<ArgumentException>(() => CloudSetup.CreateSync(_dir, new MemoryConsent(false), new Uri("http://api.example.test/")));

        using var handler = CloudSetup.CreateHttpHandler();
        Assert.False(handler.AllowAutoRedirect);

        using var ok = CloudSetup.CreateSync(_dir, new MemoryConsent(false), new Uri("https://api.example.test/"), handler);
        Assert.Equal(BaselinePack.Load().Version, ok.PackVersion);
    }

    [Fact]
    public async Task Suspended_brick_rejects_whole_plan_before_any_execution()
    {
        // الإيقاف يصل بعد الفحص (الخطة معروضة) وقبل التنفيذ.
        var suspensions = new FixedSuspensions();
        var deps = Deps(SaverAndDisk(), Registry(_calls), _log) with { Suspensions = suspensions };
        using var engine = new EngineDataSource(deps);

        var plan = await engine.GetProposedPlanAsync(CancellationToken.None);
        Assert.NotEmpty(plan.Steps);
        suspensions.Current = new Suspensions([PerformanceBrickIds.SetPowerPlan], []);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.DoesNotContain(_calls, c => c.StartsWith("apply:", StringComparison.Ordinal));
        Assert.NotEmpty(_log.Entries);
        Assert.All(_log.Entries, e =>
        {
            Assert.Equal(AuditOutcome.Rejected, e.Outcome);
            Assert.Equal(SuspensionKeys.SuspendedBrick, e.ReasonKey);
        });
        Assert.All(result.Steps, s => Assert.False(s.Succeeded));
        Assert.Contains(result.Steps, s => s.Text.Contains("أوقف المطوّر", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Suspended_recipe_rejects_whole_plan_before_any_execution()
    {
        // RecipeIdOf الإنتاجي (p => p.RecipeId): الخطة تحمل معرّف وصفتها الحقيقي.
        var suspensions = new FixedSuspensions();
        var deps = Deps(SaverAndDisk(), Registry(_calls), _log) with { Suspensions = suspensions };
        using var engine = new EngineDataSource(deps);

        var plan = await engine.GetProposedPlanAsync(CancellationToken.None);
        Assert.NotEmpty(plan.Steps);
        suspensions.Current = new Suspensions([], ["recipe.perf.power_plan_balanced"]);

        var result = await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.DoesNotContain(_calls, c => c.StartsWith("apply:", StringComparison.Ordinal));
        Assert.NotEmpty(_log.Entries);
        Assert.All(_log.Entries, e =>
        {
            Assert.Equal(AuditOutcome.Rejected, e.Outcome);
            Assert.Equal(SuspensionKeys.SuspendedBrick, e.ReasonKey);
        });
        Assert.All(result.Steps, s => Assert.False(s.Succeeded));
    }

    [Fact]
    public async Task Other_recipe_suspension_does_not_block_plan()
    {
        var deps = Deps(SaverAndDisk(), Registry(_calls), _log) with
        {
            Suspensions = new FixedSuspensions { Current = new Suspensions([], ["recipe.perf.other"]) },
        };
        using var engine = new EngineDataSource(deps);

        await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.Contains(_calls, c => c.StartsWith("apply:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Plan_report_contains_ids_and_measured_numbers_only()
    {
        PlanReport? report = null;
        var deps = Deps(SaverAndDisk(), Registry(_calls), _log, new FakeSampler(MetricKeys.FreeDiskMb, Direction.HigherIsBetter, 1000)) with
        {
            OnPlanFinished = r => report = r,
        };
        using var engine = new EngineDataSource(deps);

        await engine.ExecuteProposedPlanAsync(dryRun: false, CancellationToken.None);

        Assert.NotNull(report);
        Assert.Contains("perf.power_saver", report.CauseIds);
        Assert.Contains(PerformanceBrickIds.SetPowerPlan, report.BrickIds);
        Assert.Single(report.Comparisons);
        Assert.True(report.Applied > 0);
        Assert.Equal("recipe.perf.power_plan_balanced", report.RecipeId);
        Assert.Equal(1, report.RecipeVersion);
        Assert.Equal("power.saver_active", report.Comparisons[0].Metric.Key);
    }

    [Fact]
    public async Task Suspension_known_at_scan_excludes_recipe_from_plan()
    {
        var deps = Deps(SaverAndDisk(), Registry(_calls), _log) with
        {
            Suspensions = new FixedSuspensions { Current = new Suspensions([], ["recipe.perf.power_plan_balanced"]) },
        };
        using var engine = new EngineDataSource(deps);

        var plan = await engine.GetProposedPlanAsync(CancellationToken.None);

        Assert.Empty(plan.Steps);
    }

    [Fact]
    public async Task Telemetry_carries_recipe_id_and_version_not_bricks()
    {
        var client = new FakeCloudClient(_dir);
        using var sync = Sync(client, consent: true);
        var report = Report() with { RecipeId = "recipe.perf.power_plan_balanced", RecipeVersion = 1 };

        Assert.True(await sync.ReportAsync(report, CancellationToken.None));

        var e = Assert.Single(client.Sent);
        Assert.Equal("recipe.perf.power_plan_balanced", e.RecipeId);
        Assert.Equal(1, e.RecipeVersion);
        Assert.Empty(e.BrickIds);
    }

    [Fact]
    public async Task No_install_or_telemetry_call_when_consent_off()
    {
        var client = new FakeCloudClient(_dir);
        using var sync = Sync(client, consent: false);

        var sent = await sync.ReportAsync(Report(), CancellationToken.None);

        Assert.False(sent);
        Assert.Empty(client.Calls);
    }

    [Fact]
    public async Task Telemetry_sent_with_consent_through_sanitizer()
    {
        var client = new FakeCloudClient(_dir);
        using var sync = Sync(client, consent: true);

        Assert.True(await sync.ReportAsync(Report(), CancellationToken.None));

        Assert.Equal(["install", "telemetry"], client.Calls);
        var e = Assert.Single(client.Sent);
        Assert.Equal("0f8fad5b-d9cb-469f-a165-70867728950e", e.InstallId);
        Assert.Equal("perf.disk_full+perf.power_saver", e.ProblemSignature);
        Assert.Equal([PerformanceBrickIds.SetPowerPlan], e.BrickIds);
        Assert.Equal(MetricKeys.FreeDiskMb, e.MetricKey);
        Assert.Equal(TelemetryOutcome.Improved, e.Outcome);
        Assert.Null(e.RecipeId);
    }

    [Fact]
    public async Task Server_suspension_joins_pack_suspension_after_sync()
    {
        var client = new FakeCloudClient(_dir)
        {
            Flags = new FlagsSnapshot([PerformanceBrickIds.DisableStartup], [], new Dictionary<string, bool>(), "0.1.0", DateTimeOffset.UtcNow),
        };
        using var sync = Sync(client, consent: false);

        await sync.SyncOnceAsync(CancellationToken.None);

        Assert.Contains(PerformanceBrickIds.DisableStartup, sync.Current.BrickIds);
        Assert.DoesNotContain("install", client.Calls);
        Assert.DoesNotContain("telemetry", client.Calls);
    }

    [Fact]
    public async Task Sync_installs_only_verified_newer_pack()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = key.ExportSubjectPublicKeyInfo();
        var keyId = Convert.ToHexStringLower(SHA256.HashData(spki))[..8];
        var packJson = Encoding.UTF8.GetBytes(
            "{\"format\":1,\"version\":5,\"createdAt\":\"2026-12-13T00:00:00Z\",\"minAppVersion\":\"0.1.0\",\"rules\":[],\"recipes\":[],"
            + "\"suspended\":{\"brickIds\":[\"perf.clean_temp\"],\"recipeIds\":[]},\"notes\":\"\"}");
        var sig = Convert.ToBase64String(key.SignData(packJson, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        var sigJson = "{\"keyId\":\"" + keyId + "\",\"alg\":\"ES256\",\"sig\":\"" + sig + "\"}";

        // معدّلة بايتاً واحداً: تُرفض ويبقى المضمّن.
        var tampered = (byte[])packJson.Clone();
        tampered[^3] = (byte)' ';
        var client = new FakeCloudClient(_dir) { Pack = (tampered, sigJson) };
        using (var sync = Sync(client, consent: false, [new TrustedKey(keyId, spki)]))
        {
            await sync.SyncOnceAsync(CancellationToken.None);
            Assert.Equal(1, sync.PackVersion);
        }

        client.Pack = (packJson, sigJson);
        using var sync2 = Sync(client, consent: false, [new TrustedKey(keyId, spki)]);
        await sync2.SyncOnceAsync(CancellationToken.None);
        Assert.Equal(5, sync2.PackVersion);
        Assert.Empty(sync2.Rules);
        Assert.Contains(PerformanceBrickIds.CleanTemp, sync2.Current.BrickIds);
    }

    [Fact]
    public async Task Unsigned_flags_file_can_only_add_suspensions_never_enable()
    {
        // حزمة موقّعة v5 توقف CleanTemp وقواعدها فارغة.
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spki = key.ExportSubjectPublicKeyInfo();
        var keyId = Convert.ToHexStringLower(SHA256.HashData(spki))[..8];
        var packJson = Encoding.UTF8.GetBytes(
            "{\"format\":1,\"version\":5,\"createdAt\":\"2026-12-13T00:00:00Z\",\"minAppVersion\":\"0.1.0\",\"rules\":[],\"recipes\":[],"
            + "\"suspended\":{\"brickIds\":[\"perf.clean_temp\"],\"recipeIds\":[\"recipe.pack\"]},\"notes\":\"\"}");
        var sig = Convert.ToBase64String(key.SignData(packJson, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        var sigJson = "{\"keyId\":\"" + keyId + "\",\"alg\":\"ES256\",\"sig\":\"" + sig + "\"}";
        var keys = new[] { new TrustedKey(keyId, spki) };
        using (var first = Sync(new FakeCloudClient(_dir) { Pack = (packJson, sigJson) }, consent: false, keys))
        {
            await first.SyncOnceAsync(CancellationToken.None);
            Assert.Equal(5, first.PackVersion);
        }

        // flags.json غير موقّع: مهاجم محلي يكتب فيه إيقافاً فارغاً، وأعلاماً «تفعّل» كل شيء،
        // وحداً أدنى للإصدار مختلفاً — ويضيف إيقافاً واحداً.
        var forged = new FlagsSnapshot(
            [PerformanceBrickIds.DisableStartup],
            [],
            new Dictionary<string, bool> { ["telemetry"] = true, ["allow_all"] = true, ["perf.clean_temp"] = true },
            "0.0.0",
            DateTimeOffset.UtcNow);
        File.WriteAllText(Path.Combine(_dir, "flags.json"), System.Text.Json.JsonSerializer.Serialize(forged));

        var offline = new FakeCloudClient(_dir); // لا أعلام ولا حزمة من السيرفر
        using var sync = Sync(offline, consent: false, keys);

        // الأعلام قُرئت من القرص فعلاً (الإيقاف المضاف ظاهر)...
        Assert.Contains(PerformanceBrickIds.DisableStartup, sync.Current.BrickIds);
        // ...لكنها لا ترفع إيقاف الحزمة الموقّعة، ولا تغيّر القواعد أو الإصدار، ولا تشغّل القياس.
        Assert.Contains(PerformanceBrickIds.CleanTemp, sync.Current.BrickIds);
        Assert.Contains("recipe.pack", sync.Current.RecipeIds);
        Assert.Equal(5, sync.PackVersion);
        Assert.Empty(sync.Rules);
        Assert.False(await sync.ReportAsync(Report(), CancellationToken.None));
        Assert.Empty(offline.Calls);
    }

    private static PlanReport Report() => new(
        ["perf.power_saver", "perf.disk_full"],
        [PerformanceBrickIds.SetPowerPlan],
        [new Comparison(new Metric(MetricKeys.FreeDiskMb, MetricKeys.UnitMb, Direction.HigherIsBetter), 1000, 1500, 50, Verdict.Improved)],
        Applied: 1,
        AutoRolledBack: false);
}
