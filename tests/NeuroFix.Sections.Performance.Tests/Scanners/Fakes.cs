using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Sections.Performance.Tests.Scanners;

public sealed class FakeCpuTimes : ICpuTimes
{
    private readonly Queue<(ulong Idle, ulong Total)> _reads;

    public FakeCpuTimes(params (ulong Idle, ulong Total)[] reads) => _reads = new Queue<(ulong, ulong)>(reads);

    public bool TryRead(out ulong idle, out ulong total)
    {
        if (_reads.Count == 0)
        {
            idle = 0;
            total = 0;
            return false;
        }

        (idle, total) = _reads.Dequeue();
        return true;
    }
}

public sealed class FakeMemory : IMemoryProvider
{
    public bool TryGet(out ulong totalBytes, out ulong availableBytes)
    {
        totalBytes = 8UL * 1024 * 1024 * 1024;
        availableBytes = 2UL * 1024 * 1024 * 1024;
        return true;
    }
}

public sealed class FakeDrives : IDriveProvider
{
    public IReadOnlyList<DriveSnapshot> GetFixedDrives() =>
    [
        new DriveSnapshot("C:\\", 10L * 1024 * 1024 * 1024, 100L * 1024 * 1024 * 1024, true),
        new DriveSnapshot("D:\\", 50L * 1024 * 1024 * 1024, 100L * 1024 * 1024 * 1024, false),
    ];
}

public sealed class FakeStartup(params StartupItem[] items) : IStartupSource
{
    public IReadOnlyList<StartupItem> Read() => items;
}

public sealed class FakePower(Guid? scheme) : IPowerSchemeProvider
{
    public Guid? GetActiveScheme() => scheme;
}

public sealed class FakeProcesses(params ProcessMemory[] processes) : IProcessSource
{
    public IReadOnlyList<ProcessMemory> Snapshot() => processes;
}

public static class TestSources
{
    public static ScannerSources Fake(IReadOnlyList<TempFolder>? temp = null) => new(
        new FakeCpuTimes((0, 0), (50, 100), (100, 200), (150, 300)),
        TimeSpan.Zero,
        new FakeMemory(),
        new FakeDrives(),
        new FakeStartup(
            new StartupItem("SecurityHealth", "HKLM_Run", true),
            new StartupItem("Spotify", "HKCU_Run", true),
            new StartupItem("Discord", "HKCU_Run", false)),
        temp ?? [new TempFolder("user_temp", Path.Combine(Path.GetTempPath(), "neurofix-missing-" + Guid.NewGuid().ToString("N")))],
        new FakePower(PowerPlanScanner.PowerSaverGuid),
        new FakeProcesses(new ProcessMemory("a", 1), new ProcessMemory("b", 2)));
}
