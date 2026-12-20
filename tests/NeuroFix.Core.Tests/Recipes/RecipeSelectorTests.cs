using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Knowledge;
using NeuroFix.Core.Recipes;
using static NeuroFix.Core.Tests.Recipes.RecipeTestData;

namespace NeuroFix.Core.Tests.Recipes;

public class RecipeSelectorTests
{
    // دلو هذا الجهاز لوصفة power_plan_balanced = 16 (انظر CanaryGateTests).
    private const string PowerId = "recipe.perf.power_plan_balanced";

    private static readonly Evidence PowerSaver = Ev("power.plan", ("scheme", "PowerSaver"));

    private static IReadOnlyList<Recipe> SelectPower(Recipe recipe, DeviceContext device, Suspensions? suspended = null) =>
        RecipeSelector.Select([recipe], [CauseOf("perf.power_saver")], [PowerSaver], device, suspended ?? Suspensions.None);

    [Fact]
    public void Approved_runs_only_inside_canary()
    {
        Assert.Single(SelectPower(LabRecipe(PowerId, RecipeStatus.Approved, 25), Device()));
        Assert.Single(SelectPower(LabRecipe(PowerId, RecipeStatus.Approved, 100), Device()));
        Assert.Empty(SelectPower(LabRecipe(PowerId, RecipeStatus.Approved, 5), Device()));

        // نسبة غير مسموحة (لم تأتِ من المحلّل) لا تُنفَّذ أبداً.
        Assert.Empty(SelectPower(LabRecipe(PowerId, RecipeStatus.Approved, 50), Device()));
        Assert.Empty(SelectPower(LabRecipe(PowerId, RecipeStatus.Approved, null), Device()));
    }

    [Fact]
    public void Approved_never_runs_without_consent_or_install_id()
    {
        var recipe = LabRecipe(PowerId, RecipeStatus.Approved, 100);
        Assert.Empty(SelectPower(recipe, Device(canary: false)));
        Assert.Empty(SelectPower(recipe, Device(installId: null)));
        Assert.Empty(SelectPower(recipe, Device(installId: "  ")));

        // Active لا يحتاج Canary.
        Assert.Single(SelectPower(LabRecipe(PowerId), Device(installId: null, canary: false)));
    }

    [Fact]
    public void Suspended_recipe_not_selected()
    {
        var recipe = LabRecipe(PowerId);
        Assert.Empty(SelectPower(recipe, Device(), new Suspensions([], [PowerId])));
        Assert.Empty(SelectPower(recipe, Device(), new Suspensions(["perf.set_power_plan"], [])));
        Assert.Single(SelectPower(recipe, Device(), new Suspensions(["perf.other"], ["recipe.perf.other"])));
    }

    [Theory]
    [InlineData(RecipeStatus.Proposed)]
    [InlineData(RecipeStatus.InLab)]
    [InlineData(RecipeStatus.LabPassed)]
    [InlineData(RecipeStatus.Suspended)]
    [InlineData(RecipeStatus.Rejected)]
    [InlineData(RecipeStatus.NeedsRetest)]
    public void Proposed_InLab_LabPassed_never_selected(RecipeStatus status)
    {
        Assert.Empty(SelectPower(LabRecipe(PowerId, status, 100), Device()));
    }

    [Fact]
    public void Applicability_build_and_arch_respected()
    {
        var app = new RecipeApplicability(19045, 22631, ["x64"], [22000]);
        var recipe = LabRecipe(PowerId) with { Applicability = app };

        Assert.Single(SelectPower(recipe, Device(build: 19045)));
        Assert.Single(SelectPower(recipe, Device(build: 22631, arch: "X64")));
        Assert.Empty(SelectPower(recipe, Device(build: 19044)));
        Assert.Empty(SelectPower(recipe, Device(build: 22632)));
        Assert.Empty(SelectPower(recipe, Device(build: 22000)));
        Assert.Empty(SelectPower(recipe, Device(arch: "arm64")));
    }

    [Fact]
    public void Problem_ids_must_intersect_causes()
    {
        var recipe = LabRecipe(PowerId);
        Assert.Empty(RecipeSelector.Select([recipe], [CauseOf("perf.disk_full")], [PowerSaver], Device(), Suspensions.None));
        Assert.Empty(RecipeSelector.Select([recipe], [], [PowerSaver], Device(), Suspensions.None));
    }

    [Fact]
    public void Precondition_needs_single_evidence_matching_all_where()
    {
        var recipe = LabRecipe("recipe.perf.clean_user_temp");
        var causes = new[] { CauseOf("perf.temp_large") };

        // شرطان متحققان لكن في دليلين مختلفين ← لا اختيار.
        var split = new[]
        {
            Ev("temp.size", ("scope", "user_temp"), ("bytes", "10")),
            Ev("temp.size", ("scope", "windows_temp"), ("bytes", "999999999")),
        };
        Assert.Empty(RecipeSelector.Select([recipe], causes, split, Device(), Suspensions.None));

        var single = new[] { Ev("temp.size", ("scope", "user_temp"), ("bytes", "104857600")) };
        Assert.Single(RecipeSelector.Select([recipe], causes, single, Device(), Suspensions.None));
    }

    [Fact]
    public void Order_is_active_before_approved_then_id()
    {
        var a = LabRecipe("recipe.perf.clean_user_temp", RecipeStatus.Approved, 100);
        var b = LabRecipe("recipe.perf.clean_system_temp", RecipeStatus.Approved, 100);
        var c = LabRecipe(PowerId);
        var evidence = new[]
        {
            PowerSaver,
            Ev("temp.size", ("scope", "user_temp"), ("bytes", "204857600")),
            Ev("temp.size", ("scope", "windows_temp"), ("bytes", "204857600")),
        };

        var selected = RecipeSelector.Select(
            [a, b, c],
            [CauseOf("perf.temp_large"), CauseOf("perf.power_saver")],
            evidence,
            Device(),
            Suspensions.None);

        Assert.Equal([PowerId, "recipe.perf.clean_system_temp", "recipe.perf.clean_user_temp"], selected.Select(r => r.Id));
    }

    [Fact]
    public void Condition_matcher_keeps_rule_engine_semantics()
    {
        // نفس الدلالة: Eq رقمي، ونصي بلا حساسية لحالة الأحرف، وGte رقمي فقط.
        var recipe = LabRecipe(PowerId) with
        {
            Preconditions = [new EvidenceMatch("x", [Cond("a", Op.Eq, "1.0"), Cond("b", Op.Eq, "abc"), Cond("c", Op.Gte, "5"), Cond("d", Op.Exists, null)])],
        };
        var match = Ev("x", ("a", "1"), ("b", " ABC "), ("c", "5"), ("d", ""));
        var noMatch = Ev("x", ("a", "1"), ("b", "abc"), ("c", "five"), ("d", ""));

        Assert.Single(RecipeSelector.Select([recipe], [CauseOf("perf.power_saver")], [match], Device(), Suspensions.None));
        Assert.Empty(RecipeSelector.Select([recipe], [CauseOf("perf.power_saver")], [noMatch], Device(), Suspensions.None));
    }
}
