using System.Globalization;
using System.Runtime.InteropServices;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;

namespace NeuroFix.Sections.Performance.Fixes;

/// <summary>واجهة صغيرة لخطط الطاقة؛ تُحقن ليُختبر المنطق دون لمس إعدادات الجهاز.</summary>
public interface IPowerSchemeApi
{
    bool TryGetActiveScheme(out Guid schemeId);

    bool TrySetActiveScheme(Guid schemeId);
}

/// <summary>معرّفات خطط الطاقة المدمجة في ويندوز (ثابتة ومعروفة).</summary>
public static class PowerSchemes
{
    public static readonly Guid PowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
}

/// <summary>التنفيذ الحقيقي عبر powrprof.dll مباشرة (لا powercfg).</summary>
public sealed class PowerSchemeApi : IPowerSchemeApi
{
    public bool TryGetActiveScheme(out Guid schemeId)
    {
        schemeId = Guid.Empty;
        if (NativeMethods.PowerGetActiveScheme(IntPtr.Zero, out var pointer) != NativeMethods.ErrorSuccess
            || pointer == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            schemeId = Marshal.PtrToStructure<Guid>(pointer);
            return true;
        }
        finally
        {
            // الذاكرة التي يعيدها النظام يجب تحريرها بـ LocalFree.
            _ = NativeMethods.LocalFree(pointer);
        }
    }

    public bool TrySetActiveScheme(Guid schemeId) =>
        schemeId != Guid.Empty
        && NativeMethods.PowerSetActiveScheme(IntPtr.Zero, in schemeId) == NativeMethods.ErrorSuccess;
}

/// <summary>
/// <c>perf.set_power_plan</c>: تفعيل خطة «متوازن» أو «أداء عالٍ» بالمعرّف المعروف.
/// اللقطة تحفظ الخطة السابقة، والتراجع يعيدها.
/// </summary>
public sealed class PowerPlanBrick : IFixBrick
{
    public const string SchemeParam = "scheme";
    private const string PreviousKey = "previous";

    private static readonly string[] AllowedSchemes = ["balanced", "high_performance"];

    private readonly IPowerSchemeApi _api;
    private readonly TimeProvider _time;

    public PowerPlanBrick(IPowerSchemeApi api, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(time);
        _api = api;
        _time = time;
        Parameters = [new FixParameterSpec(SchemeParam, ParamType.Enum, Required: true, AllowedValues: AllowedSchemes)];
    }

    public string Id => PerformanceBrickIds.SetPowerPlan;

    public FixLevel Level => FixLevel.Medium;

    public bool RequiresAdmin => false;

    public IReadOnlyList<FixParameterSpec> Parameters { get; }

    public Task<Snapshot> CaptureAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        var state = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [PreviousKey] = _api.TryGetActiveScheme(out var current) ? current.ToString("D", CultureInfo.InvariantCulture) : string.Empty,
        };
        return Task.FromResult(new Snapshot(Id, _time.GetUtcNow(), state));
    }

    public Task<FixOutcome> ApplyAsync(IReadOnlyDictionary<string, string> args, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        var validation = FixParameterValidator.Validate(Parameters, args);
        if (!validation.IsValid)
        {
            return Task.FromResult(new FixOutcome(false, validation.ErrorKey ?? FixErrorKeys.ParamNotAllowed));
        }

        var target = string.Equals(args[SchemeParam], "high_performance", StringComparison.Ordinal)
            ? PowerSchemes.HighPerformance
            : PowerSchemes.Balanced;

        if (!_api.TrySetActiveScheme(target))
        {
            // مثلاً: خطة «أداء عالٍ» غير موجودة على بعض الأجهزة الحديثة.
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SystemError));
        }

        var details = new Dictionary<string, string>(StringComparer.Ordinal) { [SchemeParam] = args[SchemeParam] };
        return Task.FromResult(new FixOutcome(true, PerformanceFixKeys.PowerPlanSet, details));
    }

    public Task<FixOutcome> RollbackAsync(Snapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!string.Equals(snapshot.BrickId, Id, StringComparison.Ordinal)
            || snapshot.State is null
            || !snapshot.State.TryGetValue(PreviousKey, out var previousText)
            || !Guid.TryParseExact(previousText, "D", out var previous)
            || previous == Guid.Empty)
        {
            return Task.FromResult(new FixOutcome(false, PerformanceFixKeys.SnapshotInvalid));
        }

        return Task.FromResult(_api.TrySetActiveScheme(previous)
            ? new FixOutcome(true, PerformanceFixKeys.PowerPlanRestored)
            : new FixOutcome(false, PerformanceFixKeys.SystemError));
    }
}
