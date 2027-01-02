using System.Buffers.Binary;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Execution;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Repair.Fixes;
using NeuroFix.Sections.Repair.Metrics;
using NeuroFix.Sections.Repair.Scanners;
using NeuroFix.Sections.Repair.Services;

namespace NeuroFix.Sections.Repair.Tests;

internal sealed class FakeServices : IServiceControl
{
    public Dictionary<string, ServiceSnapshot> Map { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Calls { get; } = [];

    public ServiceOpResult FailStartWith { get; set; } = ServiceOpResult.Ok;

    public string? FailSetFor { get; set; }

    public FakeServices Add(string name, ServiceStartType start, ServiceRunState state)
    {
        Map[name] = new ServiceSnapshot(name, start, state);
        return this;
    }

    public ServiceSnapshot? Query(string name) => Map.TryGetValue(name, out var s) ? s : null;

    public ServiceOpResult SetStartType(string name, ServiceStartType startType)
    {
        Calls.Add("set:" + name + ":" + startType);
        if (!Map.TryGetValue(name, out var s))
        {
            return ServiceOpResult.NotFound;
        }

        if (string.Equals(name, FailSetFor, StringComparison.OrdinalIgnoreCase))
        {
            return ServiceOpResult.AccessDenied;
        }

        Map[name] = s with { StartType = startType };
        return ServiceOpResult.Ok;
    }

    public ServiceOpResult StartService(string name, TimeSpan timeout)
    {
        Calls.Add("start:" + name);
        if (!Map.TryGetValue(name, out var s))
        {
            return ServiceOpResult.NotFound;
        }

        if (FailStartWith != ServiceOpResult.Ok)
        {
            return FailStartWith;
        }

        if (s.StartType == ServiceStartType.Disabled)
        {
            return ServiceOpResult.Failed;
        }

        Map[name] = s with { State = ServiceRunState.Running };
        return ServiceOpResult.Ok;
    }

    public ServiceOpResult StopService(string name, TimeSpan timeout)
    {
        Calls.Add("stop:" + name);
        if (!Map.TryGetValue(name, out var s))
        {
            return ServiceOpResult.NotFound;
        }

        Map[name] = s with { State = ServiceRunState.Stopped };
        return ServiceOpResult.Ok;
    }
}

internal sealed class FakeRunner(int? exit) : ISystemToolRunner
{
    public List<string> Calls { get; } = [];

    public int? Run(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        Calls.Add(Path.GetFileName(fileName) + " " + string.Join(' ', arguments));
        return exit;
    }
}

internal sealed class FakeSntp(TimeSpan? offset) : ISntpClient
{
    public Task<TimeSpan?> TryGetOffsetAsync(CancellationToken ct) => Task.FromResult(offset);
}

internal sealed class StaticScanner(params Evidence[] evidence) : IScanner
{
    public SectionId Section => SectionId.Performance;

    public Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct) => Task.FromResult<IReadOnlyList<Evidence>>(evidence);
}

internal sealed class ThrowingScanner : IScanner
{
    public SectionId Section => SectionId.Performance;

    public Task<IReadOnlyList<Evidence>> ScanAsync(ScanDepth depth, CancellationToken ct) => throw new InvalidOperationException("boom");
}

public sealed class ClosedListTests
{
    [Fact]
    public void Only_listed_services_are_allowed()
    {
        Assert.True(RepairServices.IsAllowed("Spooler"));
        Assert.True(RepairServices.IsAllowed("spooler"));
        Assert.False(RepairServices.IsAllowed("WinDefend"));
        Assert.False(RepairServices.IsAllowed("Spooler; sc delete x"));
        Assert.False(RepairServices.IsAllowed(null));
    }

    [Fact]
    public void Real_control_refuses_unlisted_names_without_touching_the_system()
    {
        var control = new ServiceControl();
        Assert.Null(control.Query("WinDefend"));
        Assert.Equal(ServiceOpResult.Failed, control.SetStartType("WinDefend", ServiceStartType.Disabled));
        Assert.Equal(ServiceOpResult.Failed, control.StopService("WinDefend", TimeSpan.Zero));
        Assert.Equal(ServiceOpResult.Failed, control.StartService("WinDefend", TimeSpan.Zero));
    }

    [Theory]
    [InlineData(ServiceStartType.Disabled, ServiceRunState.Stopped, ServiceStartType.Manual, true)]
    [InlineData(ServiceStartType.Manual, ServiceRunState.Stopped, ServiceStartType.Manual, false)]
    [InlineData(ServiceStartType.Automatic, ServiceRunState.Stopped, ServiceStartType.Automatic, true)]
    [InlineData(ServiceStartType.Automatic, ServiceRunState.Running, ServiceStartType.Automatic, false)]
    [InlineData(ServiceStartType.Manual, ServiceRunState.Stopped, ServiceStartType.Automatic, true)]
    public void Down_rules(ServiceStartType start, ServiceRunState state, ServiceStartType defaults, bool down) =>
        Assert.Equal(down, RepairServices.IsDown(new RepairService("X", defaults), new ServiceSnapshot("X", start, state)));
}

public sealed class ScannerTests
{
    [Fact]
    public async Task Service_scanner_reports_each_group()
    {
        var fake = new FakeServices()
            .Add("Spooler", ServiceStartType.Disabled, ServiceRunState.Stopped)
            .Add("W32Time", ServiceStartType.Manual, ServiceRunState.Stopped);
        var evidence = await new ServiceStateScanner(fake, TimeProvider.System).CollectAsync(CancellationToken.None);
        var print = evidence.Single(e => e.Data["group"] == RepairServices.Print);
        var audio = evidence.Single(e => e.Data["group"] == RepairServices.Audio);
        var time = evidence.Single(e => e.Data["group"] == RepairServices.Time);
        Assert.Equal("true", print.Data["down"]);
        Assert.Equal("false", audio.Data["present"]);
        Assert.Equal("false", audio.Data["down"]);
        Assert.Equal("false", time.Data["down"]);
        Assert.Equal(SectionId.Hardware, print.Section);
    }

    [Fact]
    public async Task Time_scanner_unknown_when_server_unreachable()
    {
        var evidence = await new TimeOffsetScanner(new FakeSntp(null), TimeProvider.System).CollectAsync(CancellationToken.None);
        Assert.Equal("false", evidence[0].Data["known"]);
        var late = await new TimeOffsetScanner(new FakeSntp(TimeSpan.FromSeconds(-600.4)), TimeProvider.System).CollectAsync(CancellationToken.None);
        Assert.Equal("600", late[0].Data["offsetSeconds"]);
    }

    [Fact]
    public async Task Light_scan_skips_network_collector()
    {
        var scanner = new RepairScanner([new TimeOffsetScanner(new FakeSntp(TimeSpan.Zero), TimeProvider.System)]);
        Assert.Empty(await scanner.ScanAsync(ScanDepth.Light, CancellationToken.None));
        Assert.Single(await scanner.ScanAsync(ScanDepth.Deep, CancellationToken.None));
    }

    [Fact]
    public void Spool_count_only_counts_old_spool_files()
    {
        var dir = Directory.CreateTempSubdirectory("nf-spool-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "00001.SPL"), "x");
            File.WriteAllText(Path.Combine(dir, "00001.SHD"), "x");
            File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "00002.SPL"), "x");
            var old = DateTime.UtcNow.AddHours(-1);
            File.SetLastWriteTimeUtc(Path.Combine(dir, "00001.SPL"), old);
            File.SetLastWriteTimeUtc(Path.Combine(dir, "00001.SHD"), old);
            File.SetLastWriteTimeUtc(Path.Combine(dir, "notes.txt"), old);
            Assert.Equal(2, SpoolQueueScanner.CountStale(dir, DateTime.UtcNow.AddMinutes(-10), CancellationToken.None));
            Assert.Equal(0, SpoolQueueScanner.CountStale(Path.Combine(dir, "missing"), DateTime.UtcNow, CancellationToken.None));
            Assert.Equal(-1, SpoolQueueScanner.CountStale("relative/path", DateTime.UtcNow, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Composite_scanner_isolates_a_failing_section()
    {
        var e = new Evidence("a", SectionId.Performance, "k", "s", new Dictionary<string, string>(), DateTimeOffset.UtcNow);
        var composite = new CompositeScanner([new StaticScanner(e), new ThrowingScanner()]);
        var result = await composite.ScanAsync(ScanDepth.Light, CancellationToken.None);
        Assert.Single(result);
        Assert.Equal(1, composite.LastFailedCount);
    }
}

public sealed class SntpTests
{
    private static byte[] Reply(byte header, byte stratum, DateTime receive, DateTime transmit)
    {
        var packet = new byte[48];
        packet[0] = header;
        packet[1] = stratum;
        Write(packet.AsSpan(32, 8), receive);
        Write(packet.AsSpan(40, 8), transmit);
        return packet;
    }

    private static void Write(Span<byte> span, DateTime utc)
    {
        var since = utc - new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var seconds = (ulong)since.TotalSeconds;
        BinaryPrimitives.WriteUInt32BigEndian(span[..4], (uint)seconds);
        BinaryPrimitives.WriteUInt32BigEndian(span.Slice(4, 4), 0);
    }

    [Fact]
    public void Offset_is_computed_for_a_valid_server_reply()
    {
        var t0 = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var server = t0.AddMinutes(10);
        var offset = SntpClient.ComputeOffset(Reply(0x24, 2, server, server), t0, t0);
        Assert.NotNull(offset);
        Assert.InRange(offset!.Value.TotalSeconds, 599, 601);
    }

    [Theory]
    [InlineData(0x23, 2)] // وضع العميل لا الخادم
    [InlineData(0x24, 0)] // طبقة 0 (Kiss-o'-Death)
    [InlineData(0x24, 16)]
    [InlineData(0x0C, 2)] // إصدار 1
    public void Invalid_replies_are_rejected(byte header, byte stratum)
    {
        var t = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Null(SntpClient.ComputeOffset(Reply(header, stratum, t, t), t, t));
    }

    [Fact]
    public void Short_reply_is_rejected() =>
        Assert.Null(SntpClient.ComputeOffset(new byte[20], DateTime.UtcNow, DateTime.UtcNow));

    [Fact]
    public void Request_is_a_client_packet() => Assert.Equal(0x23, SntpClient.BuildRequest()[0]);
}

public sealed class RestoreServiceGroupTests
{
    private static Dictionary<string, string> Args(string group) => new() { [RestoreServiceGroupBrick.GroupParam] = group };

    [Fact]
    public async Task Restores_disabled_spooler_and_rolls_back_exactly()
    {
        var fake = new FakeServices().Add("Spooler", ServiceStartType.Disabled, ServiceRunState.Stopped);
        var brick = new RestoreServiceGroupBrick(fake, TimeProvider.System);
        var snapshot = await brick.CaptureAsync(Args("print"), CancellationToken.None);
        var applied = await brick.ApplyAsync(Args("print"), CancellationToken.None);
        Assert.True(applied.Succeeded);
        Assert.Equal(new ServiceSnapshot("Spooler", ServiceStartType.Automatic, ServiceRunState.Running), fake.Map["Spooler"]);

        var rolled = await brick.RollbackAsync(snapshot, CancellationToken.None);
        Assert.True(rolled.Succeeded);
        Assert.Equal(new ServiceSnapshot("Spooler", ServiceStartType.Disabled, ServiceRunState.Stopped), fake.Map["Spooler"]);
    }

    [Fact]
    public async Task Manual_update_services_are_reenabled_but_not_started()
    {
        var fake = new FakeServices()
            .Add("wuauserv", ServiceStartType.Disabled, ServiceRunState.Stopped)
            .Add("BITS", ServiceStartType.Disabled, ServiceRunState.Stopped)
            .Add("CryptSvc", ServiceStartType.Automatic, ServiceRunState.Running);
        var result = await new RestoreServiceGroupBrick(fake, TimeProvider.System).ApplyAsync(Args("update"), CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Equal(ServiceStartType.Manual, fake.Map["wuauserv"].StartType);
        Assert.Equal(ServiceRunState.Stopped, fake.Map["wuauserv"].State);
        Assert.DoesNotContain("start:wuauserv", fake.Calls);
        Assert.DoesNotContain(fake.Calls, c => c.Contains("CryptSvc", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Missing_services_mean_not_applicable()
    {
        var result = await new RestoreServiceGroupBrick(new FakeServices(), TimeProvider.System).ApplyAsync(Args("audio"), CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Equal(RepairFixKeys.NotApplicable, result.MessageKey);
    }

    [Theory]
    [InlineData("WinDefend")]
    [InlineData("print;stop")]
    [InlineData("")]
    public async Task Unknown_groups_are_rejected_before_any_call(string group)
    {
        var fake = new FakeServices().Add("Spooler", ServiceStartType.Disabled, ServiceRunState.Stopped);
        var result = await new RestoreServiceGroupBrick(fake, TimeProvider.System).ApplyAsync(Args(group), CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Empty(fake.Calls);
    }

    [Fact]
    public async Task Tampered_snapshot_is_refused()
    {
        var fake = new FakeServices().Add("Spooler", ServiceStartType.Automatic, ServiceRunState.Running);
        var brick = new RestoreServiceGroupBrick(fake, TimeProvider.System);
        var bad = new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["group"] = "print", ["Spooler"] = "Boot|Running" });
        var result = await brick.RollbackAsync(bad, CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Empty(fake.Calls);

        var foreign = new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["group"] = "nope" });
        Assert.False((await brick.RollbackAsync(foreign, CancellationToken.None)).Succeeded);
    }

    [Fact]
    public async Task Start_failure_is_reported_with_a_clear_key()
    {
        var fake = new FakeServices { FailStartWith = ServiceOpResult.Timeout }.Add("Spooler", ServiceStartType.Automatic, ServiceRunState.Stopped);
        var result = await new RestoreServiceGroupBrick(fake, TimeProvider.System).ApplyAsync(Args("print"), CancellationToken.None);
        Assert.Equal(RepairFixKeys.ServiceTimeout, result.MessageKey);
    }

    [Fact]
    public void Brick_is_admin_medium_with_enum_group_only()
    {
        var brick = new RestoreServiceGroupBrick(new FakeServices(), TimeProvider.System);
        Assert.True(brick.RequiresAdmin);
        Assert.Equal(FixLevel.Medium, brick.Level);
        var spec = Assert.Single(brick.Parameters);
        Assert.Equal(ParamType.Enum, spec.Type);
        Assert.Equal(RepairServices.FixableGroupIds, spec.AllowedValues);
        Assert.DoesNotContain(RepairServices.Installer, spec.AllowedValues!);
        Assert.DoesNotContain(RepairServices.Bluetooth, spec.AllowedValues!);
    }
}

public sealed class ReviewFixTests
{
    private static Dictionary<string, string> Args(string group) => new() { [RestoreServiceGroupBrick.GroupParam] = group };

    [Fact]
    public async Task Failure_mid_group_reverts_changes_made_in_the_same_call()
    {
        var fake = new FakeServices { FailSetFor = "BITS" }
            .Add("CryptSvc", ServiceStartType.Disabled, ServiceRunState.Stopped)
            .Add("BITS", ServiceStartType.Disabled, ServiceRunState.Stopped)
            .Add("wuauserv", ServiceStartType.Manual, ServiceRunState.Stopped);
        var result = await new RestoreServiceGroupBrick(fake, TimeProvider.System).ApplyAsync(Args("update"), CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Equal(RepairFixKeys.AccessDenied, result.MessageKey);
        Assert.Equal(new ServiceSnapshot("CryptSvc", ServiceStartType.Disabled, ServiceRunState.Stopped), fake.Map["CryptSvc"]);
    }

    [Fact]
    public async Task Rollback_never_stops_manual_services_windows_started_on_demand()
    {
        var fake = new FakeServices()
            .Add("CryptSvc", ServiceStartType.Automatic, ServiceRunState.Running)
            .Add("BITS", ServiceStartType.Manual, ServiceRunState.Stopped)
            .Add("wuauserv", ServiceStartType.Disabled, ServiceRunState.Stopped);
        var brick = new RestoreServiceGroupBrick(fake, TimeProvider.System);
        var snapshot = await brick.CaptureAsync(Args("update"), CancellationToken.None);
        Assert.True((await brick.ApplyAsync(Args("update"), CancellationToken.None)).Succeeded);
        fake.Add("BITS", ServiceStartType.Manual, ServiceRunState.Running); // ويندوز شغّلها عند الطلب
        Assert.True((await brick.RollbackAsync(snapshot, CancellationToken.None)).Succeeded);
        Assert.Equal(ServiceRunState.Running, fake.Map["BITS"].State);
        Assert.Equal(ServiceStartType.Disabled, fake.Map["wuauserv"].StartType);
    }

    [Fact]
    public async Task Print_queue_reports_failure_when_spooler_does_not_come_back()
    {
        var fake = new FakeServices { FailStartWith = ServiceOpResult.Timeout }.Add("Spooler", ServiceStartType.Automatic, ServiceRunState.Running);
        var brick = new ClearPrintQueueBrick(fake, Path.GetTempPath(), TimeProvider.System, (_, _) => 3);
        var result = await brick.ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Equal(RepairFixKeys.ServiceTimeout, result.MessageKey);
    }

    [Fact]
    public void Unsynchronized_server_reply_is_rejected()
    {
        var packet = new byte[48];
        packet[0] = 0xE4; // LI=3، VN=4، Mode=4
        packet[1] = 2;
        Assert.Null(SntpClient.ComputeOffset(packet, DateTime.UtcNow, DateTime.UtcNow));
    }

    [Fact]
    public void Request_carries_nonce_not_the_device_clock()
    {
        byte[] nonce = [1, 2, 3, 4, 5, 6, 7, 8];
        var request = SntpClient.BuildRequest(nonce);
        Assert.Equal(nonce, request[40..48]);
        Assert.All(request[1..40], b => Assert.Equal(0, b));
    }

    [Fact]
    public void Runner_only_allows_w32tm() =>
        Assert.Null(new SystemToolRunner().Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"), ["/c"], TimeSpan.FromSeconds(1), CancellationToken.None));
}

public sealed class PrintQueueTests
{
    [Fact]
    public async Task Clears_spool_files_only_and_restarts_spooler()
    {
        var dir = Directory.CreateTempSubdirectory("nf-printers-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "1.SPL"), "x");
            File.WriteAllText(Path.Combine(dir, "1.SHD"), "x");
            File.WriteAllText(Path.Combine(dir, "keep.dat"), "x");
            var fake = new FakeServices().Add("Spooler", ServiceStartType.Automatic, ServiceRunState.Running);
            var brick = new ClearPrintQueueBrick(fake, dir, TimeProvider.System);
            var result = await brick.ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
            Assert.True(result.Succeeded);

            // الحذف الآمن بالمقبض يعمل على ويندوز فقط (على لينكس لا يحذف شيئاً أبداً): البناء الآلي على ويندوز يتحقق منه.
            Assert.Equal(OperatingSystem.IsWindows() ? "2" : "0", result.Details!["deletedFiles"]);
            Assert.True(File.Exists(Path.Combine(dir, "keep.dat")));
            Assert.Equal(["stop:Spooler", "start:Spooler"], fake.Calls);
            Assert.Equal(ServiceRunState.Running, fake.Map["Spooler"].State);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Spooler_is_restarted_even_if_deletion_throws()
    {
        var fake = new FakeServices().Add("Spooler", ServiceStartType.Automatic, ServiceRunState.Running);
        var brick = new ClearPrintQueueBrick(fake, Path.GetTempPath(), TimeProvider.System, (_, _) => throw new IOException("locked"));
        await Assert.ThrowsAsync<IOException>(() => brick.ApplyAsync(new Dictionary<string, string>(), CancellationToken.None));
        Assert.Equal(ServiceRunState.Running, fake.Map["Spooler"].State);
    }

    [Fact]
    public async Task Rejects_extra_arguments_and_is_not_reversible()
    {
        var fake = new FakeServices().Add("Spooler", ServiceStartType.Automatic, ServiceRunState.Running);
        var brick = new ClearPrintQueueBrick(fake, Path.GetTempPath(), TimeProvider.System, (_, _) => 0);
        var result = await brick.ApplyAsync(new Dictionary<string, string> { ["path"] = "C:\\" }, CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Empty(fake.Calls);
        var rollback = await brick.RollbackAsync(new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string>()), CancellationToken.None);
        Assert.Equal(ExecutionKeys.NotReversible, rollback.MessageKey);
    }
}

public sealed class ResyncTimeTests
{
    [Fact]
    public async Task Starts_time_service_then_runs_w32tm_with_fixed_arguments()
    {
        var fake = new FakeServices().Add("W32Time", ServiceStartType.Manual, ServiceRunState.Stopped);
        var runner = new FakeRunner(0);
        var result = await new ResyncTimeBrick(fake, runner, TimeProvider.System).ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Equal(["start:W32Time"], fake.Calls);
        Assert.Equal(["w32tm.exe /resync /force"], runner.Calls);
    }

    [Fact]
    public async Task Disabled_time_service_is_not_touched()
    {
        var fake = new FakeServices().Add("W32Time", ServiceStartType.Disabled, ServiceRunState.Stopped);
        var runner = new FakeRunner(0);
        var result = await new ResyncTimeBrick(fake, runner, TimeProvider.System).ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.Equal(RepairFixKeys.TimeServiceDisabled, result.MessageKey);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task Tool_failure_is_reported()
    {
        var fake = new FakeServices().Add("W32Time", ServiceStartType.Manual, ServiceRunState.Running);
        var result = await new ResyncTimeBrick(fake, new FakeRunner(null), TimeProvider.System).ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.Equal(RepairFixKeys.TimeResyncFailed, result.MessageKey);
    }

    [Fact]
    public void Runner_refuses_tools_outside_system32() =>
        Assert.Null(new SystemToolRunner().Run("/tmp/evil.exe", ["/x"], TimeSpan.FromSeconds(1), CancellationToken.None));
}

public sealed class MetricTests
{
    [Fact]
    public async Task Service_down_sampler_flags_and_throws_when_absent()
    {
        var group = RepairServices.Find(RepairServices.Print)!;
        var fake = new FakeServices().Add("Spooler", ServiceStartType.Disabled, ServiceRunState.Stopped);
        var sampler = new ServiceGroupDownSampler(group, fake);
        Assert.Equal("svc.print_down", sampler.Metric.Key);
        Assert.Equal(1.0, await sampler.SampleAsync(CancellationToken.None));
        fake.Add("Spooler", ServiceStartType.Automatic, ServiceRunState.Running);
        Assert.Equal(0.0, await sampler.SampleAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ServiceGroupDownSampler(group, new FakeServices()).SampleAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Time_sampler_reports_absolute_seconds()
    {
        Assert.Equal(600, await new TimeOffsetSampler(new FakeSntp(TimeSpan.FromSeconds(-600))).SampleAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new TimeOffsetSampler(new FakeSntp(null)).SampleAsync(CancellationToken.None));
    }

    [Fact]
    public void Every_group_has_a_metric_key_used_by_recipes()
    {
        Assert.Equal(RepairMetricKeys.PrintServiceDown, RepairMetricKeys.ServiceDownKey(RepairServices.Print));
        Assert.Equal(RepairMetricKeys.AudioServiceDown, RepairMetricKeys.ServiceDownKey(RepairServices.Audio));
        Assert.Equal(RepairMetricKeys.UpdateServicesDown, RepairMetricKeys.ServiceDownKey(RepairServices.Update));
        Assert.Equal(RepairMetricKeys.TimeServiceDown, RepairMetricKeys.ServiceDownKey(RepairServices.Time));
    }
}

internal sealed class ThrowingCollector : IRepairCollector
{
    public bool DeepOnly => false;

    public Task<IReadOnlyList<Evidence>> CollectAsync(CancellationToken ct) => throw new InvalidOperationException("boom");
}

public sealed class RepairScannerIsolationTests
{
    [Fact]
    public async Task A_failing_collector_does_not_drop_the_others()
    {
        var scanner = new RepairScanner([new ThrowingCollector(), new TimeOffsetScanner(new FakeSntp(TimeSpan.Zero), TimeProvider.System)]);
        var evidence = await scanner.ScanAsync(ScanDepth.Deep, CancellationToken.None);
        Assert.Single(evidence);
        Assert.Equal(1, scanner.LastFailedCount);
    }
}
