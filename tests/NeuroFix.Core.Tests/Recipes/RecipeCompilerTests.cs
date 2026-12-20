using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Recipes;
using static NeuroFix.Core.Tests.Recipes.RecipeTestData;

namespace NeuroFix.Core.Tests.Recipes;

public class RecipeCompilerTests
{
    private static readonly RecipeForEach AllEnabledHkcu = new(
        "startup.item",
        [new RecipeCondition("enabled", Op.Eq, "true"), new RecipeCondition("location", Op.Eq, "HKCU_Run")],
        10);

    private static Recipe StartupRecipe(int max = 10) =>
        Simple("recipe.t.startup", [new RecipeStep("b.disable", new Dictionary<string, string> { ["name"] = "{{item.name}}" }, AllEnabledHkcu with { Max = max })]);

    [Fact]
    public void Template_value_from_evidence_is_validated_not_trusted()
    {
        var registry = Registry(NameBrick("b.disable"));
        var evidence = new[]
        {
            StartupItem(new string('a', 300)),
            StartupItem("..\\x"),
            StartupItem("a;b"),
            StartupItem("{{item.name}}"),
            StartupItem("OneDrive"),
        };

        var compiled = RecipeCompiler.Compile(StartupRecipe(), evidence, registry, "plan-1");

        Assert.NotNull(compiled);
        var step = Assert.Single(compiled.Plan.Steps);
        Assert.Equal("OneDrive", step.Args["name"]);
    }

    [Fact]
    public void Evidence_value_with_template_syntax_never_used_even_without_pattern()
    {
        // لبنة بلا نمط: القيمة الحرفية «{{item.name}}» من الأدلة تُرفض رغم ذلك (لا تفسير ثانٍ للقالب).
        var loose = new FakeBrick("b.loose", parameters: [new FixParameterSpec("name", ParamType.String)]);
        var recipe = Simple("recipe.t.loose", [new RecipeStep("b.loose", new Dictionary<string, string> { ["name"] = "{{item.name}}" }, AllEnabledHkcu)]);

        Assert.Null(RecipeCompiler.Compile(recipe, [StartupItem("{{item.name}}"), StartupItem("x}}")], Registry(loose), "p"));
    }

    [Fact]
    public void All_evidence_invalid_returns_null()
    {
        Assert.Null(RecipeCompiler.Compile(StartupRecipe(), [StartupItem("a;b")], Registry(NameBrick("b.disable")), "p"));
        Assert.Null(RecipeCompiler.Compile(StartupRecipe(), [], Registry(NameBrick("b.disable")), "p"));
    }

    [Fact]
    public void ForEach_respects_max_and_where()
    {
        var evidence = new List<Evidence>
        {
            StartupItem("Disabled", enabled: false),
            StartupItem("Machine", location: "HKLM_Run"),
        };
        for (var i = 0; i < 5; i++)
        {
            evidence.Add(StartupItem("App" + i));
        }

        evidence.Add(StartupItem("App0")); // مكرر لا يُكرر الخطوة

        var compiled = RecipeCompiler.Compile(StartupRecipe(max: 3), evidence, Registry(NameBrick("b.disable")), "p");

        Assert.NotNull(compiled);
        Assert.Equal(["App0", "App1", "App2"], compiled.Plan.Steps.Select(s => s.Args["name"]));

        var all = RecipeCompiler.Compile(StartupRecipe(), evidence, Registry(NameBrick("b.disable")), "p");
        Assert.Equal(["App0", "App1", "App2", "App3", "App4"], all!.Plan.Steps.Select(s => s.Args["name"]));
    }

    [Fact]
    public void Evidence_template_takes_first_evidence_of_kind()
    {
        var recipe = Simple("recipe.t.ev", [Step("b.scope", ("scope", "{{evidence.temp.size.scope}}"))]);
        var evidence = new[] { Ev("temp.size", ("scope", "user")), Ev("temp.size", ("scope", "windows_temp")) };

        var compiled = RecipeCompiler.Compile(recipe, evidence, Registry(ScopeBrick("b.scope")), "p");

        Assert.Equal("user", Assert.Single(compiled!.Plan.Steps).Args["scope"]);
        Assert.Null(RecipeCompiler.Compile(recipe, [Ev("other", ("scope", "user"))], Registry(ScopeBrick("b.scope")), "p"));
    }

    [Fact]
    public void Bad_template_in_constructed_recipe_returns_null()
    {
        var concat = Simple("recipe.t.bad", [Step("b.scope", ("scope", "x{{evidence.temp.size.scope}}"))]);
        var itemOutside = Simple("recipe.t.bad", [Step("b.scope", ("scope", "{{item.scope}}"))]);
        var registry = Registry(ScopeBrick("b.scope"));
        var evidence = new[] { Ev("temp.size", ("scope", "user")) };

        Assert.Null(RecipeCompiler.Compile(concat, evidence, registry, "p"));
        Assert.Null(RecipeCompiler.Compile(itemOutside, evidence, registry, "p"));
    }

    [Fact]
    public void Unregistered_brick_returns_null()
    {
        var recipe = Simple("recipe.t.x", [Step("b.scope", ("scope", "user")), Step("b.ghost", ("scope", "user"))]);
        Assert.Null(RecipeCompiler.Compile(recipe, [], Registry(ScopeBrick("b.scope")), "p"));
    }

    [Fact]
    public void Literal_invalid_step_dropped_alone()
    {
        var recipe = Simple("recipe.t.x", [Step("b.scope", ("scope", "nope")), Step("b.scope", ("scope", "user"))]);
        var compiled = RecipeCompiler.Compile(recipe, [], Registry(ScopeBrick("b.scope")), "p");
        Assert.Equal("user", Assert.Single(compiled!.Plan.Steps).Args["scope"]);
    }

    [Fact]
    public void Level_and_admin_computed_from_bricks()
    {
        var registry = Registry(ScopeBrick("b.safe"), ScopeBrick("b.medium", FixLevel.Medium, admin: true));
        var recipe = Simple("recipe.t.x", [Step("b.safe", ("scope", "user")), Step("b.medium", ("scope", "windows_temp"))]);

        var compiled = RecipeCompiler.Compile(recipe, [], registry, "p");

        Assert.NotNull(compiled);
        Assert.Equal(FixLevel.Medium, compiled.Level);
        Assert.True(compiled.RequiresAdmin);

        var safeOnly = RecipeCompiler.Compile(Simple("recipe.t.y", [Step("b.safe", ("scope", "user"))]), [], registry, "p");
        Assert.Equal(FixLevel.Safe, safeOnly!.Level);
        Assert.False(safeOnly.RequiresAdmin);
    }

    [Fact]
    public void Plan_carries_recipe_id()
    {
        var recipe = Simple("recipe.t.carry", [Step("b.scope", ("scope", "user"))]);
        var compiled = RecipeCompiler.Compile(recipe, [], Registry(ScopeBrick("b.scope")), "plan-42");

        Assert.NotNull(compiled);
        Assert.Equal("plan-42", compiled.Plan.Id);
        Assert.Equal("recipe.t.carry", compiled.Plan.RecipeId);
        Assert.Equal(RecipeKeys.PlanReason, compiled.Plan.ReasonKey);
        Assert.Same(recipe, compiled.Recipe);
    }

    [Fact]
    public void Lab_startup_recipe_compiles_from_real_shape()
    {
        var recipe = LabRecipe("recipe.perf.disable_startup_user");
        var evidence = new[]
        {
            StartupItem("Spotify"),
            StartupItem("SecurityHealth", essential: true),
            StartupItem("Teams", location: "StartupFolder"),
            StartupItem("Vendor", location: "HKLM_Run"),
        };

        var compiled = RecipeCompiler.Compile(recipe, evidence, Registry(NameBrick("perf.disable_startup")), "p");

        Assert.Equal(["Spotify", "Teams"], compiled!.Plan.Steps.Select(s => s.Args["name"]));
    }
}
