using System.Globalization;
using System.Xml.Linq;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;
using NeuroFix.Core.Knowledge;
using NeuroFix.Core.Measurement;
using NeuroFix.Core.Recipes;
using NeuroFix.Sections.Performance.Fixes;
using NeuroFix.Sections.Performance.Metrics;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Composition.Tests;

/// <summary>لبنة وهمية بنفس معرّف ومعاملات اللبنة الحقيقية؛ لا تلمس الجهاز وتسجّل ما طُلب منها.</summary>
public sealed class FakeBrick(IFixBrick real, ICollection<string> calls) : IFixBrick
{
    public string Id => real.Id;

    public FixLevel Level => real.Level;

    public bool RequiresAdmin => real.RequiresAdmin;

    public IReadOnlyList<FixParameterSpec> Parameters => real.Parameters;

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct) =>
        Task.FromResult(new Snapshot(Id, DateTimeOffset.UnixEpoch, new Dictionary<string, string>(args)));

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        calls.Add("apply:" + Id);
        return Task.FromResult(new FixOutcome(true, "fix.ok"));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct)
    {
        calls.Add("rollback:" + Id);
        return Task.FromResult(Id is PerformanceBrickIds.CleanTemp or PerformanceBrickIds.CleanSystemTemp
            ? new FixOutcome(false, ExecutionKeys.NotReversible)
            : new FixOutcome(true, "fix.restored"));
    }
}

public sealed class FakeScanner(IReadOnlyList<Evidence> evidence) : IScanner
{
    public SectionId Section => SectionId.Performance;

    public int Scans { get; private set; }

    public Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct)
    {
        Scans++;
        return Task.FromResult(evidence);
    }
}

public sealed class FakeLauncher : IElevationLauncher
{
    public bool Cancel { get; init; }

    private readonly List<ElevationRequest> _requests = [];

    public IReadOnlyList<ElevationRequest> Requests => _requests;

    public Task<ElevationLaunchResult> RunAsync(ElevationRequest request, CancellationToken ct)
    {
        _requests.Add(request);
        if (Cancel)
        {
            return Task.FromResult(new ElevationLaunchResult(ElevationLaunchStatus.Cancelled, null, ElevationKeys.Cancelled));
        }

        var steps = request.Plan.Steps
            .Select((s, i) => new ElevationStepResult(i, s.BrickId, AuditOutcome.Applied, "fix.ok", "{}"))
            .ToArray();
        return Task.FromResult(new ElevationLaunchResult(
            ElevationLaunchStatus.Completed,
            new ElevationResponse(request.RequestId, true, null, steps),
            null));
    }
}

public sealed class FakeSampler(string key, Direction direction, double value) : IMetricSampler
{
    public int Samples { get; private set; }

    public Metric Metric { get; } = new(key, MetricKeys.UnitMb, direction);

    /// <summary>القيمة بعد أول <see cref="BeforeAfter.Samples"/> قياسات (لمحاكاة تحسّن أو سوء)؛ null = ثابتة.</summary>
    public double? After { get; init; }

    public Task<double> SampleAsync(CancellationToken ct)
    {
        Samples++;
        return Task.FromResult(After is { } a && Samples > BeforeAfter.Samples ? a : value);
    }
}

public sealed class InMemoryAuditLog : IAuditLog
{
    private readonly List<AuditEntry> _entries = [];

    public IReadOnlyList<AuditEntry> Entries => _entries;

    public Task InitializeAsync(CancellationToken ct) => Task.CompletedTask;

    public Task<long> AppendAsync(AuditEntry entry, CancellationToken ct)
    {
        var id = _entries.Count + 1L;
        _entries.Add(entry with { Id = id });
        return Task.FromResult(id);
    }

    public Task<IReadOnlyList<AuditEntry>> RecentAsync(int limit, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<AuditEntry>>(_entries.AsEnumerable().Reverse().Take(limit).ToList());
}

/// <summary>أدوات بناء الأدلة والمحرك للاختبار.</summary>
public static class TestEngine
{
    private static readonly Lazy<Dictionary<string, string>> Arabic = new(() => LoadResw("ar-SA"));

    public static Dictionary<string, string> LoadResw(string language)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NeuroFix.slnx")))
        {
            dir = dir.Parent;
        }

        var root = dir?.FullName ?? throw new InvalidOperationException("NeuroFix.slnx not found.");
        var path = Path.Combine(root, "src", "NeuroFix.App", "Strings", language, "Resources.resw");
        return XDocument.Load(path).Root!
            .Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? string.Empty, StringComparer.Ordinal);
    }

    public static EngineText ArabicText() => new(k => Arabic.Value.TryGetValue(k, out var v) ? v : null);

    public static IFixRegistry Registry(ICollection<string> calls, params string[] onlyIds) =>
        new FixRegistry(PerformanceFixCatalog.CreateAll()
            .Where(b => onlyIds.Length == 0 || onlyIds.Contains(b.Id))
            .Select(b => (IFixBrick)new FakeBrick(b, calls)));

    public static IReadOnlyList<DiagnosisRule> Rules() => RuleLoader.Load(PerformanceRules.LoadJson());

    public static Evidence Ev(string id, string kind, params (string Key, string Value)[] data) =>
        new(id, SectionId.Performance, kind, kind, data.ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal), DateTimeOffset.UnixEpoch);

    public static Evidence SystemDisk(double usedPercent) => Ev(
        "disk.volume:C:",
        "disk.volume",
        ("drive", "C:"),
        ("freeMb", "10240"),
        ("totalMb", "240000"),
        ("usedPercent", usedPercent.ToString(CultureInfo.InvariantCulture)),
        ("isSystem", "true"));

    public static Evidence Power(string scheme) => Ev("power.plan", "power.plan", ("scheme", scheme));

    public static Evidence Memory(double usedPercent) => Ev(
        "perf.memory",
        "perf.memory",
        ("usedPercent", usedPercent.ToString(CultureInfo.InvariantCulture)),
        ("totalMb", "16000"),
        ("usedMb", "8000"));

    public static IEnumerable<Evidence> Startup(params (string Name, string Location)[] items)
    {
        yield return Ev(
            "startup.items",
            "startup.items",
            ("count", items.Length.ToString(CultureInfo.InvariantCulture)),
            ("nonEssentialCount", items.Length.ToString(CultureInfo.InvariantCulture)));
        for (var i = 0; i < items.Length; i++)
        {
            yield return Ev(
                "startup.item:" + i.ToString(CultureInfo.InvariantCulture),
                "startup.item",
                ("name", items[i].Name),
                ("location", items[i].Location),
                ("enabled", "true"),
                ("essential", EssentialStartup.IsEssential(items[i].Name) ? "true" : "false"));
        }
    }

    /// <summary>دليل حجم مجلد مؤقت كما يكتبه TempSizeScanner.</summary>
    public static Evidence Temp(string scope, long bytes) =>
        Ev("temp.size:" + scope, "temp.size", ("scope", scope), ("bytes", bytes.ToString(CultureInfo.InvariantCulture)));

    /// <summary>جهاز اختبار ثابت (ويندوز 11، x64) بلا Canary.</summary>
    public static DeviceContext Device(string? installId = null, bool consent = false) =>
        new(26100, "x64", installId, consent && installId is not null);

    /// <summary>الوصفات الخمس المضمّنة (Active) كما تُشحن مع التطبيق.</summary>
    public static IReadOnlyList<Recipe> BaselineRecipes() => BaselinePack.Load().Recipes;

    /// <summary>مقاييس العقد 2 الأربعة بقيم ثابتة (لا تلمس الجهاز).</summary>
    public static IMetricSampler[] PerfSamplers(double value = 100) =>
    [
        new FakeSampler(PerformanceMetricKeys.TempUserMb, Direction.LowerIsBetter, value),
        new FakeSampler(PerformanceMetricKeys.TempSystemMb, Direction.LowerIsBetter, value),
        new FakeSampler(PerformanceMetricKeys.StartupEnabledCount, Direction.LowerIsBetter, value),
        new FakeSampler(PerformanceMetricKeys.PowerSaverActive, Direction.LowerIsBetter, value),
    ];

    /// <summary>تبعيات المحرك كما في الإنتاج (وصفات الحزمة المضمّنة، والمقاييس، و<c>RecipeIdOf</c>) لكن بوهميات.</summary>
    public static EngineDependencies Deps(
        IReadOnlyList<Evidence> evidence,
        IFixRegistry registry,
        IAuditLog log,
        IElevationLauncher launcher,
        params IMetricSampler[] samplers) =>
        new(
            new FakeScanner(evidence),
            Rules(),
            registry,
            log,
            launcher,
            [.. samplers, .. PerfSamplers()],
            TimeProvider.System,
            TimeSpan.Zero,
            ArabicText())
        {
            RecipesProvider = BaselineRecipes,
            DeviceProvider = () => Device(),
            RecipeIdOf = p => p.RecipeId,
        };

    public static EngineDataSource Create(
        IReadOnlyList<Evidence> evidence,
        IFixRegistry registry,
        IAuditLog log,
        IElevationLauncher launcher,
        params IMetricSampler[] samplers) =>
        new(Deps(evidence, registry, log, launcher, samplers));
}
