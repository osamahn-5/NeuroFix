using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Sections.Performance.Tests.Fixes;

public sealed class StartupDisableBrickTests : IDisposable
{
    private readonly TestRegistryRoot _reg = new();
    private readonly TempDir _startupFolder = new();

    public void Dispose()
    {
        _reg.Dispose();
        _startupFolder.Dispose();
    }

    private StartupDisableBrick CreateBrick() =>
        new(PerformanceBrickIds.DisableStartup, requiresAdmin: false, Microsoft.Win32.Registry.CurrentUser, _reg.BasePath, _startupFolder.Path, TimeProvider.System);

    private static Dictionary<string, string> Args(string name) => new() { ["name"] = name };

    [Fact]
    public async Task Disable_startup_then_rollback_restores_exact_bytes()
    {
        _reg.AddRunEntry("NeuroFixTestApp");
        byte[] original = [0x02, 0, 0, 0, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77, 0x88];
        _reg.SetApproved("Run", "NeuroFixTestApp", original);
        var brick = CreateBrick();

        var snapshot = await brick.CaptureAsync(Args("neurofixtestapp"), CancellationToken.None);
        var applied = await brick.ApplyAsync(Args("neurofixtestapp"), CancellationToken.None);

        Assert.True(applied.Succeeded, applied.MessageKey);
        var disabled = Assert.IsType<byte[]>(_reg.GetApproved("Run", "NeuroFixTestApp"));
        Assert.Equal(12, disabled.Length);
        Assert.Equal(0x03, disabled[0]);

        var rolledBack = await brick.RollbackAsync(snapshot, CancellationToken.None);

        Assert.True(rolledBack.Succeeded, rolledBack.MessageKey);
        Assert.Equal(original, Assert.IsType<byte[]>(_reg.GetApproved("Run", "NeuroFixTestApp")));
    }

    [Fact]
    public async Task Rollback_removes_value_that_did_not_exist_before()
    {
        _reg.AddRunEntry("FreshApp");
        var brick = CreateBrick();

        var snapshot = await brick.CaptureAsync(Args("FreshApp"), CancellationToken.None);
        Assert.True((await brick.ApplyAsync(Args("FreshApp"), CancellationToken.None)).Succeeded);
        Assert.NotNull(_reg.GetApproved("Run", "FreshApp"));

        Assert.True((await brick.RollbackAsync(snapshot, CancellationToken.None)).Succeeded);
        Assert.Null(_reg.GetApproved("Run", "FreshApp"));
    }

    [Fact]
    public async Task Startup_folder_item_is_disabled_by_its_real_file_name()
    {
        File.WriteAllBytes(Path.Combine(_startupFolder.Path, "Helper App.lnk"), new byte[3]);
        var brick = CreateBrick();

        var outcome = await brick.ApplyAsync(Args("helper app.lnk"), CancellationToken.None);

        Assert.True(outcome.Succeeded, outcome.MessageKey);
        Assert.NotNull(_reg.GetApproved("StartupFolder", "Helper App.lnk"));
        Assert.True(File.Exists(Path.Combine(_startupFolder.Path, "Helper App.lnk"))); // لا نلمس الاختصار نفسه.
    }

    [Fact]
    public async Task Unknown_startup_item_fails_without_change()
    {
        _reg.AddRunEntry("SomethingElse");
        var brick = CreateBrick();

        var outcome = await brick.ApplyAsync(Args("Missing"), CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal(PerformanceFixKeys.TargetNotFound, outcome.MessageKey);
        Assert.Equal(0, _reg.ApprovedValueCount("Run"));
        Assert.Equal(0, _reg.ApprovedValueCount("StartupFolder"));
    }

    [Theory]
    [InlineData(@"..\..\evil")]
    [InlineData("a;b")]
    [InlineData("")]
    public async Task Invalid_name_is_rejected_without_change(string name)
    {
        var brick = CreateBrick();

        var outcome = await brick.ApplyAsync(Args(name), CancellationToken.None);

        Assert.False(outcome.Succeeded);
        Assert.Equal(0, _reg.ApprovedValueCount("Run"));
    }

    [Fact]
    public async Task Tampered_snapshot_is_rejected_without_change()
    {
        _reg.AddRunEntry("App");
        var brick = CreateBrick();
        var tampered = new[]
        {
            new Snapshot("perf.other", DateTimeOffset.UtcNow, new Dictionary<string, string> { ["location"] = "Run", ["name"] = "App", ["existed"] = "false" }),
            new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["location"] = @"..\..\Policies", ["name"] = "App", ["existed"] = "false" }),
            new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["location"] = "Run", ["name"] = "a|b", ["existed"] = "false" }),
            new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["location"] = "Run", ["name"] = "App", ["existed"] = "true", ["kind"] = "String", ["value"] = "AAAA" }),
            new Snapshot(brick.Id, DateTimeOffset.UtcNow, new Dictionary<string, string> { ["location"] = "Run", ["name"] = "App", ["existed"] = "true", ["kind"] = "Binary", ["value"] = new string('A', 400) }),
        };

        foreach (var snapshot in tampered)
        {
            var outcome = await brick.RollbackAsync(snapshot, CancellationToken.None);
            Assert.False(outcome.Succeeded);
            Assert.Equal(PerformanceFixKeys.SnapshotInvalid, outcome.MessageKey);
        }

        Assert.Equal(0, _reg.ApprovedValueCount("Run"));
    }

    [Fact]
    public void Name_parameter_uses_plan_pattern()
    {
        var spec = Assert.Single(CreateBrick().Parameters);
        Assert.Equal(ParamType.String, spec.Type);
        Assert.True(FixParameterValidator.Validate(CreateBrick().Parameters, Args("OneDrive (x64)-v2.1")).IsValid);
    }

    [Theory]
    [InlineData("SecurityHealth")]
    [InlineData("securityhealthsystray")]
    [InlineData("Windows Defender")]
    public async Task Essential_security_items_are_never_disabled_even_from_a_crafted_plan(string name)
    {
        // خطة لم تمر عبر PlanBuilder (برنامج خبيث يشغّل المساعد، أو خطة ذكاء اصطناعي): اللبنة نفسها ترفض.
        _reg.AddRunEntry(name);
        var brick = CreateBrick();

        var applied = await brick.ApplyAsync(Args(name), CancellationToken.None);

        Assert.False(applied.Succeeded);
        Assert.Equal(FixErrorKeys.ParamNotAllowed, applied.MessageKey);
        Assert.Equal(0, _reg.ApprovedValueCount("Run"));
    }
}
