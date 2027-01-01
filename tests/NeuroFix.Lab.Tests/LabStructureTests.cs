using NeuroFix.Core.Contracts;
using NeuroFix.Lab;
using NeuroFix.Lab.Scenarios;

namespace NeuroFix.Lab.Tests;

public class LabStructureTests
{
    private static string RecipesDir() => Path.Combine(TestData.RepoRoot(), "lab", "recipes");

    [Fact]
    public void Every_lab_recipe_has_exactly_one_scenario()
    {
        var recipes = LabRecipeLoader.LoadAll(RecipesDir());
        var scenarios = LabScenarioCatalog.CreateAll();

        Assert.Equal(12, recipes.Count);
        Assert.Equal(recipes.Count, scenarios.Count);
        foreach (var file in recipes)
        {
            Assert.Single(scenarios, s => string.Equals(s.RecipeId, file.Recipe.Id, StringComparison.Ordinal));
        }

        foreach (var scenario in scenarios)
        {
            Assert.Single(recipes, f => string.Equals(f.Recipe.Id, scenario.RecipeId, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Lab_recipes_load_as_proposed_with_sha_of_exact_text()
    {
        foreach (var file in LabRecipeLoader.LoadAll(RecipesDir()))
        {
            Assert.Equal(RecipeStatus.Proposed, file.Recipe.Status);
            Assert.Null(file.Recipe.CanaryPercent);
            var expected = Convert.ToHexStringLower(
                System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(file.Definition)));
            Assert.Equal(expected, file.DefinitionSha256);
            var onDisk = File.ReadAllBytes(Path.Combine(RecipesDir(), file.Recipe.Id + ".json"));
            Assert.Equal(onDisk, System.Text.Encoding.UTF8.GetBytes(file.Definition));
        }
    }

    [Fact]
    public void Recipe_with_wrong_file_name_rejected()
    {
        var text = File.ReadAllText(Path.Combine(RecipesDir(), "recipe.perf.clean_user_temp.json"));
        Assert.Throws<InvalidOperationException>(() => LabRecipeLoader.Parse(text, "recipe.perf.other_name"));
    }

    [Fact]
    public void No_src_project_references_lab()
    {
        var projects = Directory.GetFiles(Path.Combine(TestData.RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories);
        Assert.NotEmpty(projects);
        foreach (var project in projects)
        {
            var text = File.ReadAllText(project);
            Assert.DoesNotContain("NeuroFix.Lab", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("lab\\", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("lab/", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Scenario_constructors_touch_nothing()
    {
        // إنشاء السيناريوهات لا يكتب ولا يقرأ شيئاً من الجهاز؛ كل الأثر في InjectAsync بعد الحارس.
        var scenarios = LabScenarioCatalog.CreateAll();
        Assert.Equal(12, scenarios.Select(s => s.RecipeId).Distinct(StringComparer.Ordinal).Count());
        Assert.False(Directory.Exists(Path.Combine(Path.GetTempPath(), "NeuroFixLab")));
    }
}
