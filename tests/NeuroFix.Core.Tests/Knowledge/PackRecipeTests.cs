using System.Text;
using System.Text.Json.Nodes;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Knowledge;
using static NeuroFix.Core.Tests.Recipes.RecipeTestData;

namespace NeuroFix.Core.Tests.Knowledge;

public class PackRecipeTests
{
    private static string Entry(string id = "recipe.perf.clean_user_temp", string status = "\"Active\"", string? canary = null)
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "lab", "recipes", id + ".json")))!.AsObject();
        node["status"] = JsonNode.Parse(status);
        if (canary is not null)
        {
            node["canaryPercent"] = JsonNode.Parse(canary);
        }

        return node.ToJsonString();
    }

    private static PackVerification VerifyWithRecipes(params string[] recipes)
    {
        using var signer = new TestSigner();
        var text = Encoding.UTF8.GetString(PackJson.Make(version: 5))
            .Replace("\"recipes\": [],", "\"recipes\": [" + string.Join(",", recipes) + "],", StringComparison.Ordinal);
        var pack = Encoding.UTF8.GetBytes(text);
        return PackVerifier.Verify(pack, signer.Sign(pack), [signer.Trusted], installedVersion: 1, PackJson.AppVersion);
    }

    [Fact]
    public void Pack_with_valid_recipes_parses_them()
    {
        var result = VerifyWithRecipes(
            Entry(),
            Entry("recipe.perf.power_plan_balanced", "\"Approved\"", "25"));

        Assert.True(result.Ok);
        Assert.Equal(2, result.Pack!.Recipes.Count);
        Assert.Equal(RecipeStatus.Active, result.Pack.Recipes[0].Status);
        Assert.Equal(RecipeStatus.Approved, result.Pack.Recipes[1].Status);
        Assert.Equal(25, result.Pack.Recipes[1].CanaryPercent);
    }

    [Fact]
    public void Pack_with_one_bad_recipe_rejected_whole()
    {
        var bad = Entry("recipe.perf.power_plan_balanced", "\"Approved\"", "10");
        var result = VerifyWithRecipes(Entry(), bad);

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.Malformed, result.Reason);
        Assert.Null(result.Pack);

        // وصفة بلا حالة (كملفات المختبر) لا تُقبل داخل الحزمة.
        var labFile = File.ReadAllText(Path.Combine(RepoRoot(), "lab", "recipes", "recipe.perf.clean_user_temp.json"));
        Assert.Equal(PackRejectReason.Malformed, VerifyWithRecipes(labFile).Reason);
    }

    [Fact]
    public void Duplicate_recipe_id_in_pack_rejected()
    {
        var result = VerifyWithRecipes(Entry(), Entry("recipe.perf.clean_user_temp", "\"Approved\"", "5"));

        Assert.False(result.Ok);
        Assert.Equal(PackRejectReason.Malformed, result.Reason);
    }

    [Fact]
    public void Baseline_contains_five_active_recipes_equal_to_lab_files()
    {
        var baseline = BaselinePack.Load();
        Assert.Equal(5, baseline.Recipes.Count);
        Assert.All(baseline.Recipes, r => Assert.Equal(RecipeStatus.Active, r.Status));
        Assert.All(baseline.Recipes, r => Assert.Null(r.CanaryPercent));

        // مقارنة دلالية لكل وصفة مع ملفها في lab/recipes بعد حذف status.
        var root = RepoRoot();
        var packNode = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "src", "NeuroFix.Core", "Knowledge", "baseline.pack.json")))!;
        var entries = packNode["recipes"]!.AsArray();
        // الوصفات الجديدة تبقى في lab/recipes فقط حتى تنجح في المختبر ويعتمدها المطوّر من اللوحة
        // (تصل للمستخدمين في حزمة موقّعة لاحقاً)؛ الحزمة المضمّنة لا تضم إلا الوصفات الخمس الأصلية.
        var labFiles = Directory.GetFiles(Path.Combine(root, "lab", "recipes"), "*.json");
        Assert.True(labFiles.Length >= entries.Count);

        foreach (var entry in entries)
        {
            var copy = entry!.DeepClone().AsObject();
            Assert.Equal("Active", copy["status"]!.GetValue<string>());
            copy.Remove("status");
            var id = copy["id"]!.GetValue<string>();
            var lab = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "lab", "recipes", id + ".json")));
            Assert.True(JsonNode.DeepEquals(lab, copy), id);
        }
    }
}
