using System.Runtime.InteropServices;
using NeuroFix.Core.Contracts;

namespace NeuroFix.Sections.Performance.Scanners;

public interface IMemoryProvider
{
    bool TryGet(out ulong totalBytes, out ulong availableBytes);
}

public sealed class SystemMemoryProvider : IMemoryProvider
{
    public bool TryGet(out ulong totalBytes, out ulong availableBytes)
    {
        var status = new NativeMethods.MemoryStatusEx
        {
            Length = (uint)Marshal.SizeOf<NativeMethods.MemoryStatusEx>(),
        };
        if (NativeMethods.GlobalMemoryStatusEx(ref status))
        {
            totalBytes = status.TotalPhys;
            availableBytes = status.AvailPhys;
            return true;
        }

        totalBytes = 0;
        availableBytes = 0;
        return false;
    }
}

/// <summary>perf.memory: usedPercent, totalMb, usedMb.</summary>
public sealed class MemoryScanner : IEvidenceCollector
{
    private const double BytesPerMb = 1024d * 1024d;

    private readonly IMemoryProvider _provider;
    private readonly TimeProvider _time;

    public MemoryScanner(IMemoryProvider provider, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(time);
        _provider = provider;
        _time = time;
    }

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct)
    {
        if (!_provider.TryGet(out var total, out var available) || total == 0)
        {
            return Task.FromResult<IReadOnlyList<Evidence>>([]);
        }

        var used = total > available ? total - available : 0;
        var usedPercent = Math.Clamp(used * 100d / total, 0, 100);
        var evidence = EvidenceFactory.Create(
            "perf.memory",
            "perf.memory",
            "الذاكرة المستخدمة " + Fmt.D(usedPercent) + "%",
            _time,
            ("usedPercent", Fmt.D(usedPercent)),
            ("totalMb", Fmt.L((long)(total / BytesPerMb))),
            ("usedMb", Fmt.L((long)(used / BytesPerMb))));
        return Task.FromResult<IReadOnlyList<Evidence>>([evidence]);
    }
}
