using NeuroFix.Core.Recipes;

namespace NeuroFix.Core.Tests.Recipes;

public class CanaryGateTests
{
    private const string InstallId = "00000000-0000-4000-8000-000000000000";
    private const string RecipeId = "recipe.perf.power_plan_balanced";

    [Fact]
    public void Deterministic_and_matches_reference_vector()
    {
        // حُسب يدوياً من التعريف: SHA-256("00000000-0000-4000-8000-000000000000:recipe.perf.power_plan_balanced")
        // أول 4 بايتات = 6592b0bc = 1704112316، باقي القسمة على 100 = 16 ← الدلو 16.
        Assert.False(CanaryGate.IsIncluded(InstallId, RecipeId, 16));
        Assert.True(CanaryGate.IsIncluded(InstallId, RecipeId, 17));
        Assert.False(CanaryGate.IsIncluded(InstallId, RecipeId, 5));
        Assert.True(CanaryGate.IsIncluded(InstallId, RecipeId, 25));

        for (var i = 0; i < 3; i++)
        {
            Assert.True(CanaryGate.IsIncluded(InstallId, RecipeId, 25));
        }
    }

    [Fact]
    public void Percent_100_includes_all_0_none()
    {
        for (var i = 0; i < 200; i++)
        {
            var id = Guid.NewGuid().ToString();
            Assert.True(CanaryGate.IsIncluded(id, RecipeId, 100));
            Assert.False(CanaryGate.IsIncluded(id, RecipeId, 0));
        }
    }

    [Fact]
    public void Missing_install_id_never_included()
    {
        Assert.False(CanaryGate.IsIncluded(null!, RecipeId, 100));
        Assert.False(CanaryGate.IsIncluded("", RecipeId, 100));
    }

    [Fact]
    public void Roughly_uniform_buckets()
    {
        var included = Enumerable.Range(0, 2000).Count(i => CanaryGate.IsIncluded("install-" + i, RecipeId, 25));
        Assert.InRange(included, 380, 620);
    }
}
