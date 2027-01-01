using NeuroFix.Core.Contracts;
using NeuroFix.Sections.Repair.Fixes;
using NeuroFix.Sections.Repair.Services;
using NeuroFix.Sections.Repair.Updates;

namespace NeuroFix.Sections.Repair.Tests;

internal sealed class FakeEvents(IReadOnlyList<(int Id, DateTimeOffset At)>? events) : IUpdateEventSource
{
    public IReadOnlyList<(int Id, DateTimeOffset At)>? Read(TimeSpan window) => events;
}

internal sealed class FakeProbe(params bool?[] results) : IUpdateScanProbe
{
    public int Calls { get; private set; }

    public bool? TryScan(TimeSpan timeout, CancellationToken ct) => results[Math.Min(Calls++, results.Length - 1)];
}

public sealed class UpdateHealthTests
{
    private static readonly DateTimeOffset T0 = new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Failures_are_counted_only_after_the_last_success()
    {
        var events = new[] { (20, T0), (25, T0.AddHours(1)), (26, T0.AddHours(2)), (25, T0.AddHours(3)), (31, T0.AddHours(4)), (99, T0.AddHours(5)) };
        Assert.Equal(2, UpdateHealth.FailuresSinceLastSuccess(events));
        Assert.Equal(0, UpdateHealth.FailuresSinceLastSuccess([(25, T0), (19, T0.AddMinutes(1))]));
    }

    [Fact]
    public void Order_is_by_time_not_by_arrival()
    {
        var events = new[] { (25, T0.AddHours(3)), (26, T0.AddHours(2)), (20, T0.AddHours(4)) };
        Assert.Equal(2, UpdateHealth.FailuresSinceLastSuccess(events));
    }

    [Fact]
    public async Task Unreadable_log_is_unknown_not_healthy()
    {
        var unknown = await new UpdateFailuresScanner(new FakeEvents(null), TimeProvider.System).CollectAsync(CancellationToken.None);
        Assert.Equal("false", unknown[0].Data["known"]);
        var failing = await new UpdateFailuresScanner(new FakeEvents([(25, T0), (25, T0.AddMinutes(1)), (20, T0.AddMinutes(2))]), TimeProvider.System)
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
    public void Rename_refuses_other_parent_directories()
    {
        Directory.CreateDirectory(Sd);
        Assert.False(ResetUpdateComponentsBrick.TryRename(Sd, Path.Combine(_root, "sub", "x")));
        Assert.True(Directory.Exists(Sd));
    }
}
