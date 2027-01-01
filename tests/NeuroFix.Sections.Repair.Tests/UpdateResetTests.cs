using NeuroFix.Core.Contracts;
using NeuroFix.Sections.Repair.Fixes;
using NeuroFix.Sections.Repair.Services;
using NeuroFix.Sections.Repair.Updates;

namespace NeuroFix.Sections.Repair.Tests;

internal sealed class FakeEvents(IReadOnlyList<UpdateEvent>? events) : IUpdateEventSource
{
    public IReadOnlyList<UpdateEvent>? Read(TimeSpan window) => events;
}

internal sealed class FakeProbe(params bool?[] results) : IUpdateScanProbe
{
    public int Calls { get; private set; }

    public bool? TryScan(TimeSpan timeout, CancellationToken ct) => results[Math.Min(Calls++, results.Length - 1)];
}

public sealed class UpdateHealthTests
{
    private static readonly DateTimeOffset T0 = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public UpdateHealthTests() => UpdateScanCache.Reset();

    [Fact]
    public async Task Deep_scan_collector_reports_a_real_failed_search()
    {
        var collector = new UpdateScanCollector(new FakeProbe(false), () => null, TimeProvider.System);
        Assert.True(collector.DeepOnly);
        var e = (await collector.CollectAsync(CancellationToken.None))[0];
        Assert.Equal(UpdateHealth.EvidenceKind, e.Kind);
        Assert.Equal("true", e.Data["known"]);
        Assert.Equal("true", e.Data["failing"]);
    }

    [Fact]
    public async Task Unavailable_search_is_no_verdict_and_is_not_cached()
    {
        var probe = new FakeProbe(null, false);
        var first = (await new UpdateScanCollector(probe, () => null, TimeProvider.System).CollectAsync(CancellationToken.None))[0];
        Assert.Equal("false", first.Data["known"]);
        Assert.Equal("false", first.Data["failing"]);
        Assert.Equal(1.0, await new UpdateScanSampler(probe, () => null).SampleAsync(CancellationToken.None));
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public async Task Events_scanner_sets_failing_at_threshold()
    {
        var e = (await new UpdateFailuresScanner(new FakeEvents([E(25, 0), E(25, 1)]), TimeProvider.System).CollectAsync(CancellationToken.None))[0];
        Assert.Equal("false", e.Data["failing"]);
    }

    private static UpdateEvent E(int id, double hours, uint? code = null) => new(id, T0.AddHours(hours), code);

    [Fact]
    public void Scan_failures_reset_on_scan_success_but_install_failures_do_not()
    {
        var events = new[] { E(20, 0), E(25, 1), E(26, 2), E(25, 3), E(31, 4), E(99, 5) };
        Assert.Equal(3, UpdateHealth.FailuresSinceLastSuccess(events)); // 20 قائم + 25 و31 بعد آخر 26
        Assert.Equal(0, UpdateHealth.FailuresSinceLastSuccess([E(20, 0), E(19, 1)]));
    }

    [Fact]
    public void Network_errors_are_not_update_faults()
    {
        var offline = new[] { E(25, 0, 0x8024402C), E(25, 1, 0x80072EE7), E(31, 2, 0x80072EFD), E(25, 3, 0x80244022) };
        Assert.Equal(0, UpdateHealth.FailuresSinceLastSuccess(offline));
        Assert.Equal(1, UpdateHealth.FailuresSinceLastSuccess([E(25, 0, 0x80248007)]));
    }

    [Theory]
    [InlineData("0x8024402C", 0x8024402Cu)]
    [InlineData(unchecked((int)0x80070002), 0x80070002u)]
    public void Error_code_parsing_is_strict(object value, uint expected) =>
        Assert.Equal(expected, UpdateEventSource.ParseErrorCode(value));

    [Theory]
    [InlineData("8024402C")]
    [InlineData("0xZZ")]
    [InlineData("0x123456789")]
    [InlineData(null)]
    public void Malformed_error_codes_are_ignored(object? value) => Assert.Null(UpdateEventSource.ParseErrorCode(value));

    [Fact]
    public void Order_is_by_time_not_by_arrival()
    {
        var events = new[] { E(25, 3), E(26, 2), E(25, 4) };
        Assert.Equal(2, UpdateHealth.FailuresSinceLastSuccess(events));
    }

    [Fact]
    public async Task Unreadable_log_is_unknown_not_healthy()
    {
        var unknown = await new UpdateFailuresScanner(new FakeEvents(null), TimeProvider.System).CollectAsync(CancellationToken.None);
        Assert.Equal("false", unknown[0].Data["known"]);
        var failing = await new UpdateFailuresScanner(new FakeEvents([E(25, 0), E(25, 0.1), E(20, 0.2)]), TimeProvider.System)
            .CollectAsync(CancellationToken.None);
        Assert.Equal("3", failing[0].Data["failures"]);
        Assert.Equal(SectionId.Updates, failing[0].Section);
    }

    [Fact]
    public async Task Sampler_reuses_a_real_scan_only_while_the_folder_is_the_same()
    {
        var identity = (DateTime?)new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var probe = new FakeProbe(false, true);
        var sampler = new UpdateScanSampler(probe, () => identity);
        Assert.Equal(1.0, await sampler.SampleAsync(CancellationToken.None));
        Assert.Equal(1.0, await sampler.SampleAsync(CancellationToken.None));
        Assert.Equal(1, probe.Calls);

        identity = identity.Value.AddMinutes(5); // إعادة الضبط أنشأت مجلداً جديداً
        Assert.Equal(0.0, await sampler.SampleAsync(CancellationToken.None));
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public async Task Sampler_throws_when_no_scan_could_run()
    {
        var sampler = new UpdateScanSampler(new FakeProbe((bool?)null), () => null);
        await Assert.ThrowsAsync<InvalidOperationException>(() => sampler.SampleAsync(CancellationToken.None));
    }
}

public sealed class ResetUpdateComponentsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("nf-wu-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Sd => Path.Combine(_root, "SoftwareDistribution");

    private string Cat => Path.Combine(_root, "catroot2");

    private ResetUpdateComponentsBrick Brick(FakeServices services) =>
        new(services, TimeProvider.System, () => Sd, () => Cat);

    private static FakeServices Services() => new FakeServices()
        .Add("wuauserv", ServiceStartType.Manual, ServiceRunState.Running)
        .Add("BITS", ServiceStartType.Manual, ServiceRunState.Stopped)
        .Add("CryptSvc", ServiceStartType.Automatic, ServiceRunState.Running);

    [Fact]
    public async Task Renames_both_folders_restarts_services_and_rolls_back_exactly()
    {
        Directory.CreateDirectory(Path.Combine(Sd, "DataStore"));
        File.WriteAllText(Path.Combine(Sd, "DataStore", "DataStore.edb"), "old");
        Directory.CreateDirectory(Cat);
        var services = Services();
        var brick = Brick(services);
        var snapshot = await brick.CaptureAsync(new Dictionary<string, string>(), CancellationToken.None);

        var result = await brick.ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Equal("2", result.Details!["renamedFolders"]);
        Assert.False(Directory.Exists(Sd));
        var stamp = snapshot.State![ResetUpdateComponentsBrick.StampKey];
        Assert.True(File.Exists(Path.Combine(Sd + ".nfbak-" + stamp, "DataStore", "DataStore.edb")));
        Assert.Equal(["stop:wuauserv", "stop:CryptSvc", "start:CryptSvc", "start:wuauserv"], services.Calls);
        Assert.Equal(ServiceStartType.Manual, services.Map["BITS"].StartType);

        Directory.CreateDirectory(Sd); // ويندوز أنشأ مجلداً جديداً
        var rolled = await brick.RollbackAsync(snapshot, CancellationToken.None);
        Assert.True(rolled.Succeeded);
        Assert.Equal("old", File.ReadAllText(Path.Combine(Sd, "DataStore", "DataStore.edb")));
        Assert.True(Directory.Exists(Sd + ".nfnew-" + stamp));
        Assert.True(Directory.Exists(Cat));
    }

    [Fact]
    public async Task Existing_target_name_fails_without_partial_change()
    {
        Directory.CreateDirectory(Sd);
        Directory.CreateDirectory(Cat);
        var services = Services();
        var brick = Brick(services);
        var snapshot = await brick.CaptureAsync(new Dictionary<string, string>(), CancellationToken.None);
        Directory.CreateDirectory(Cat + ".nfbak-" + snapshot.State![ResetUpdateComponentsBrick.StampKey]);

        var result = await brick.ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Equal(RepairFixKeys.FolderLocked, result.MessageKey);
        Assert.True(Directory.Exists(Sd)); // أُعيد الأول كما كان
        Assert.Equal(ServiceRunState.Running, services.Map["wuauserv"].State);
        Assert.Equal(ServiceRunState.Running, services.Map["CryptSvc"].State);
    }

    [Theory]
    [InlineData("../../etc")]
    [InlineData("2027")]
    [InlineData("20270101000000x")]
    public async Task Tampered_stamp_is_refused_before_touching_anything(string stamp)
    {
        var services = Services();
        var brick = Brick(services);
        var bad = new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { [ResetUpdateComponentsBrick.StampKey] = stamp });
        var result = await brick.RollbackAsync(bad, CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Empty(services.Calls);
    }

    [Fact]
    public async Task Rejects_arguments_and_is_sensitive_admin()
    {
        var services = Services();
        var brick = Brick(services);
        Assert.Equal(FixLevel.Sensitive, brick.Level);
        Assert.True(brick.RequiresAdmin);
        var result = await brick.ApplyAsync(new Dictionary<string, string> { ["path"] = "C:\\" }, CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.Empty(services.Calls);
    }

    [Fact]
    public async Task Service_restart_failure_reverts_the_renames()
    {
        Directory.CreateDirectory(Sd);
        var services = Services();
        services.FailStartWith = ServiceOpResult.Timeout;
        var brick = Brick(services);
        _ = await brick.CaptureAsync(new Dictionary<string, string>(), CancellationToken.None);
        var result = await brick.ApplyAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.False(result.Succeeded);
        Assert.True(Directory.Exists(Sd));
        Assert.Empty(Directory.GetDirectories(_root, "*.nfbak-*"));
    }

    [Fact]
    public async Task Rollback_restores_running_state_but_never_start_types_from_the_snapshot()
    {
        Directory.CreateDirectory(Sd);
        var services = Services();
        var brick = Brick(services);
        var snapshot = await brick.CaptureAsync(new Dictionary<string, string>(), CancellationToken.None);
        Assert.True((await brick.ApplyAsync(new Dictionary<string, string>(), CancellationToken.None)).Succeeded);
        var state = new Dictionary<string, string>(snapshot.State!) { ["CryptSvc"] = "Disabled|Running" };
        var forged = snapshot with { State = state };
        Assert.True((await brick.RollbackAsync(forged, CancellationToken.None)).Succeeded);
        Assert.Equal(ServiceStartType.Automatic, services.Map["CryptSvc"].StartType);
        Assert.Equal(ServiceRunState.Running, services.Map["CryptSvc"].State);
    }

    [Fact]
    public void Rename_refuses_other_parent_directories()
    {
        Directory.CreateDirectory(Sd);
        Assert.False(ResetUpdateComponentsBrick.TryRename(Sd, Path.Combine(_root, "sub", "x")));
        Assert.True(Directory.Exists(Sd));
    }
}
