using NeuroFix.Core.Contracts;
using NeuroFix.Core.Fixes;
using NeuroFix.Sections.Performance.Fixes;

namespace NeuroFix.Sections.Performance.Tests.Fixes;

public sealed class PerformanceFixCatalogTests
{
    [Fact]
    public void Catalog_registers_all_bricks_with_plan_metadata()
    {
        var registry = new FixRegistry(PerformanceFixCatalog.CreateAll());

        AssertBrick(registry, PerformanceBrickIds.CleanTemp, FixLevel.Safe, admin: false, "scope", "user");
        AssertBrick(registry, PerformanceBrickIds.CleanSystemTemp, FixLevel.Safe, admin: true, "scope", "update_cache", "windows_temp");
        AssertBrick(registry, PerformanceBrickIds.DisableStartup, FixLevel.Safe, admin: false, "name");
        AssertBrick(registry, PerformanceBrickIds.DisableStartupMachine, FixLevel.Safe, admin: true, "name");
        AssertBrick(registry, PerformanceBrickIds.SetPowerPlan, FixLevel.Medium, admin: false, "scheme", "balanced", "high_performance");
        Assert.Equal(5, registry.All.Count);
    }

    [Fact]
    public void Admin_and_user_sets_are_disjoint_and_flagged_correctly()
    {
        Assert.All(PerformanceFixCatalog.CreateUserBricks(), b => Assert.False(b.RequiresAdmin));
        Assert.All(PerformanceFixCatalog.CreateAdminBricks(), b => Assert.True(b.RequiresAdmin));
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\Temp", true)]
    [InlineData(@"C:\Users\me\AppData\Local\Temp\", true)]
    [InlineData(@"D:\tmp", true)]
    [InlineData(@"C:\Users\me", false)]
    [InlineData(@"C:\", false)]
    [InlineData(@"Temp", false)]
    [InlineData("", false)]
    public void Plausible_temp_root(string path, bool expected) =>
        Assert.Equal(expected, PerformanceFixCatalog.IsPlausibleTempRoot(path));

    private static void AssertBrick(IFixRegistry registry, string id, FixLevel level, bool admin, string param, params string[] allowed)
    {
        Assert.True(registry.TryGet(id, out var brick));
        Assert.Equal(level, brick.Level);
        Assert.Equal(admin, brick.RequiresAdmin);
        var spec = Assert.Single(brick.Parameters);
        Assert.Equal(param, spec.Name);
        if (allowed.Length > 0)
        {
            Assert.Equal(allowed, spec.AllowedValues!.ToArray());
        }
    }
}
