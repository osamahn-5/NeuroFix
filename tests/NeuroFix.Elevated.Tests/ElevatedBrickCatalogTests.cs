namespace NeuroFix.Elevated.Tests;

public class ElevatedBrickCatalogTests
{
    private static readonly string[] ExpectedIds = ["perf.clean_system_temp", "perf.disable_startup_machine", "repair.clear_print_queue", "repair.reset_update_components", "repair.restore_service_group", "repair.resync_time"];

    [Fact]
    public void Production_catalog_has_only_admin_bricks_from_closed_lists()
    {
        var registry = new ElevatedBrickCatalog().CreateRegistry();

        Assert.All(registry.All, b => Assert.True(b.RequiresAdmin));
        Assert.Equal(
            ExpectedIds,
            registry.All.Select(b => b.Id).Order(StringComparer.Ordinal).ToArray());
        Assert.False(registry.TryGet("perf.clean_temp", out _));
        Assert.False(registry.TryGet("perf.set_power_plan", out _));
    }
}
