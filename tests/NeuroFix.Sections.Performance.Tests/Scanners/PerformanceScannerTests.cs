using System.Text.Json;
using NeuroFix.Core.Contracts;
using NeuroFix.Sections.Performance.Scanners;

namespace NeuroFix.Sections.Performance.Tests.Scanners;

public class PerformanceScannerTests
{
    private static readonly string[] KnownSchemes = ["PowerSaver", "Balanced", "HighPerformance", "Other"];

    private static PerformanceScanner Fake() => new(TimeProvider.System, TestSources.Fake());

    [Fact]
    public async Task Light_scan_has_only_cpu_memory_disk()
    {
        var evidence = await Fake().ScanAsync(ScanDepth.Light, CancellationToken.None);

        var kinds = evidence.Select(e => e.Kind).ToHashSet();
        Assert.Equal(new HashSet<string> { "perf.cpu", "perf.memory", "disk.volume" }, kinds);
        Assert.All(evidence, e => Assert.Equal(SectionId.Performance, e.Section));
    }

    [Fact]
    public async Task Deep_scan_has_all_kinds()
    {
        var evidence = await Fake().ScanAsync(ScanDepth.Deep, CancellationToken.None);

        var kinds = evidence.Select(e => e.Kind).ToHashSet();
        foreach (var expected in new[]
        {
            "perf.cpu", "perf.memory", "disk.volume", "startup.items", "startup.item", "temp.size", "power.plan", "process.top",
        })
        {
            Assert.Contains(expected, kinds);
        }
    }

    [Fact]
    public async Task Cpu_usage_is_average_of_samples()
    {
        var cpu = new CpuScanner(new FakeCpuTimes((0, 0), (50, 100), (100, 200), (150, 300)), TimeProvider.System, TimeSpan.Zero);

        var evidence = Assert.Single(await cpu.CollectAsync(CancellationToken.None));

        Assert.Equal("50", evidence.Data["usagePercent"]);
    }

    [Fact]
    public async Task Missing_temp_folder_counts_zero()
    {
        var missing = Path.Combine(Path.GetTempPath(), "neurofix-missing-" + Guid.NewGuid().ToString("N"));
        var scanner = new TempSizeScanner([new TempFolder("user_temp", missing)], TimeProvider.System);

        var evidence = Assert.Single(await scanner.CollectAsync(CancellationToken.None));

        Assert.Equal("temp.size", evidence.Kind);
        Assert.Equal("0", evidence.Data["bytes"]);
        Assert.Equal("0", evidence.Data["fileCount"]);
    }

    [Fact]
    public async Task Temp_folder_counts_real_files()
    {
        var dir = Directory.CreateTempSubdirectory("neurofix-test-");
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(dir.FullName, "a.bin"), new byte[100]);
            Directory.CreateDirectory(Path.Combine(dir.FullName, "sub"));
            await File.WriteAllBytesAsync(Path.Combine(dir.FullName, "sub", "b.bin"), new byte[50]);
            var scanner = new TempSizeScanner([new TempFolder("user_temp", dir.FullName)], TimeProvider.System);

            var evidence = Assert.Single(await scanner.CollectAsync(CancellationToken.None));

            Assert.Equal("150", evidence.Data["bytes"]);
            Assert.Equal("2", evidence.Data["fileCount"]);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Startup_counts_only_enabled_non_essential()
    {
        var scanner = new StartupScanner(
            new FakeStartup(
                new StartupItem("SecurityHealth", "HKLM_Run", true),
                new StartupItem("Spotify", "HKCU_Run", true),
                new StartupItem("Discord", "HKCU_Run", false)),
            TimeProvider.System);

        var evidence = await scanner.CollectAsync(CancellationToken.None);

        var summary = Assert.Single(evidence, e => e.Kind == "startup.items");
        Assert.Equal("3", summary.Data["count"]);
        Assert.Equal("1", summary.Data["nonEssentialCount"]);
        Assert.Equal(3, evidence.Count(e => e.Kind == "startup.item"));
    }

    [Fact]
    public void Essential_startup_list_matches_known_names()
    {
        Assert.True(EssentialStartup.IsEssential("SecurityHealth"));
        Assert.True(EssentialStartup.IsEssential("rtkaudu service64".Replace(" ", string.Empty, StringComparison.Ordinal)));
        Assert.False(EssentialStartup.IsEssential("Spotify"));
    }

    [Fact]
    public async Task Top_processes_limited_to_five_sorted_descending()
    {
        var processes = Enumerable.Range(1, 8).Select(i => new ProcessMemory("p" + i, i * 1024L * 1024)).ToArray();
        var scanner = new TopProcessScanner(new FakeProcesses(processes), TimeProvider.System);

        var evidence = await scanner.CollectAsync(CancellationToken.None);

        Assert.Equal(5, evidence.Count);
        Assert.Equal("p8", evidence[0].Data["name"]);
        Assert.Equal("8", evidence[0].Data["workingSetMb"]);
    }

    [Fact]
    public async Task Power_scheme_is_classified()
    {
        var scanner = new PowerPlanScanner(new FakePower(PowerPlanScanner.PowerSaverGuid), TimeProvider.System);
        var other = new PowerPlanScanner(new FakePower(Guid.NewGuid()), TimeProvider.System);

        Assert.Equal("PowerSaver", Assert.Single(await scanner.CollectAsync(CancellationToken.None)).Data["scheme"]);
        Assert.Equal("Other", Assert.Single(await other.CollectAsync(CancellationToken.None)).Data["scheme"]);
    }

    [Fact]
    public async Task Disk_marks_system_drive_and_percent()
    {
        var scanner = new DiskScanner(new FakeDrives(), TimeProvider.System);

        var evidence = await scanner.CollectAsync(CancellationToken.None);

        var system = Assert.Single(evidence, e => e.Data["isSystem"] == "true");
        Assert.Equal("90", system.Data["usedPercent"]);
        Assert.Equal("C:", system.Data["drive"]);
    }

    [Fact]
    public async Task Real_scan_on_windows_returns_values_in_range()
    {
        var scanner = new PerformanceScanner();

        var evidence = await scanner.ScanAsync(ScanDepth.Deep, CancellationToken.None);

        var cpu = Assert.Single(evidence, e => e.Kind == "perf.cpu");
        InRange(cpu.Data["usagePercent"]);
        var memory = Assert.Single(evidence, e => e.Kind == "perf.memory");
        InRange(memory.Data["usedPercent"]);
        foreach (var disk in evidence.Where(e => e.Kind == "disk.volume"))
        {
            InRange(disk.Data["usedPercent"]);
        }

        Assert.Contains(evidence, e => e.Kind == "disk.volume");
        var power = Assert.Single(evidence, e => e.Kind == "power.plan");
        Assert.Contains(power.Data["scheme"], KnownSchemes);
        Assert.True(evidence.Count(e => e.Kind == "process.top") <= TopProcessScanner.TopCount);
    }

    [Fact]
    public void Rules_file_has_expected_rules()
    {
        using var doc = JsonDocument.Parse(PerformanceRules.LoadJson());

        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        var ids = doc.RootElement.EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        Assert.True(ids.Count >= 4);
        foreach (var expected in new[] { "perf.disk_full", "perf.startup_heavy", "perf.power_saver", "perf.memory_pressure" })
        {
            Assert.Contains(expected, ids);
        }

        foreach (var rule in doc.RootElement.EnumerateArray())
        {
            Assert.Equal("Performance", rule.GetProperty("section").GetString());
            Assert.NotEmpty(rule.GetProperty("conditions").EnumerateArray());
            foreach (var c in rule.GetProperty("conditions").EnumerateArray())
            {
                Assert.True(Enum.TryParse<RuleOp>(c.GetProperty("op").GetString(), out _));
                Assert.InRange(c.GetProperty("weight").GetDouble(), 0, 1);
            }
        }
    }

    private enum RuleOp
    {
        Gt,
        Gte,
        Lt,
        Lte,
        Eq,
        Exists,
    }

    private static void InRange(string value)
    {
        var number = double.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(number, 0, 100);
    }
}
