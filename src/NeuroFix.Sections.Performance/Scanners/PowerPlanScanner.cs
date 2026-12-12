using System.Runtime.InteropServices;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

public interface IPowerSchemeProvider
{
    /// <summary>معرّف خطة الطاقة النشطة أو null إن تعذّرت القراءة.</summary>
    Guid? GetActiveScheme();
}

public sealed class SystemPowerSchemeProvider : IPowerSchemeProvider
{
    public Guid? GetActiveScheme()
    {
        var status = NativeMethods.PowerGetActiveScheme(0, out var ptr);
        if (status != 0 || ptr == 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStructure<Guid>(ptr);
        }
        finally
        {
            _ = NativeMethods.LocalFree(ptr);
        }
    }
}

/// <summary>power.plan: scheme = PowerSaver | Balanced | HighPerformance | Other.</summary>
public sealed class PowerPlanScanner : IEvidenceCollector
{
    public static readonly Guid PowerSaverGuid = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid BalancedGuid = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformanceGuid = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    private readonly IPowerSchemeProvider _provider;
    private readonly TimeProvider _time;

    public PowerPlanScanner(IPowerSchemeProvider provider, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(time);
        _provider = provider;
        _time = time;
    }

    public static string Classify(Guid scheme)
    {
        if (scheme == PowerSaverGuid)
        {
            return "PowerSaver";
        }

        if (scheme == BalancedGuid)
        {
            return "Balanced";
        }

        return scheme == HighPerformanceGuid ? "HighPerformance" : "Other";
    }

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        var active = _provider.GetActiveScheme();
        if (active is null)
        {
            return Task.FromResult<IReadOnlyList<Evidence>>([]);
        }

        var scheme = Classify(active.Value);
        var evidence = EvidenceFactory.Create(
            "power.plan",
            "power.plan",
            "خطة الطاقة: " + scheme,
            _time,
            ("scheme", scheme));
        return Task.FromResult<IReadOnlyList<Evidence>>([evidence]);
    }
}
