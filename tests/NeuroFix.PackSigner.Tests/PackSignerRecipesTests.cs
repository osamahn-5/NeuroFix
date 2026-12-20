using System.Text;
using System.Text.Json.Nodes;

namespace NeuroFix.PackSigner.Tests;

public sealed class PackSignerRecipesTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NeuroFix.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir.FullName;
    }

    private static JsonObject LabRecipe(string id, string status, int? canary = null)
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "lab", "recipes", id + ".json")))!.AsObject();
        node["status"] = status;
        if (canary is not null)
        {
            node["canaryPercent"] = canary.Value;
        }

        return node;
    }

    private string Write(string name, string text)
    {
        string path = _dir.File(name);
        File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));
        return path;
    }

    private string PackWithSuspended(params string[] recipeIds)
    {
        var node = JsonNode.Parse(Packs.Valid)!.AsObject();
        node["suspended"]!["recipeIds"] = new JsonArray(recipeIds.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray());
        return Write("pack.json", node.ToJsonString());
    }

    private static string Export(IEnumerable<JsonObject> recipes, params string[] suspended) =>
        new JsonObject
        {
            ["recipes"] = new JsonArray(recipes.Select(r => (JsonNode?)r).ToArray()),
            ["suspendedRecipeIds"] = new JsonArray(suspended.Select(id => (JsonNode?)JsonValue.Create(id)).ToArray()),
        }.ToJsonString();

    [Fact]
    public void Recipes_command_replaces_and_merges_suspensions()
    {
        string pack = PackWithSuspended("recipe.perf.old_one", "recipe.perf.clean_user_temp");
        string export = Write("export.json", Export(
            [
                LabRecipe("recipe.perf.power_plan_balanced", "Active"),
                LabRecipe("recipe.perf.clean_system_temp", "Approved", 25),
            ],
            "recipe.perf.clean_user_temp",
            "recipe.perf.disable_startup_user"));

        var run = new CliRun(new FakePasswordPrompt());
        Assert.Equal(Cli.ExitOk, run.Run("recipes", "--pack", pack, "--from", export));

        byte[] bytes = File.ReadAllBytes(pack);
        Assert.Equal(new PackInfo(3, 2), PackFormat.Inspect(bytes)); // الإصدار لا يتغير
        var root = JsonNode.Parse(bytes)!;
        Assert.Equal(
            ["recipe.perf.power_plan_balanced", "recipe.perf.clean_system_temp"],
            root["recipes"]!.AsArray().Select(r => r!["id"]!.GetValue<string>()));
        Assert.Equal(
            ["recipe.perf.old_one", "recipe.perf.clean_user_temp", "recipe.perf.disable_startup_user"],
            root["suspended"]!["recipeIds"]!.AsArray().Select(r => r!.GetValue<string>()));
        Assert.Equal(25, root["recipes"]![1]!["canaryPercent"]!.GetValue<int>());

        string output = run.Out.ToString();
        Assert.Contains("2 وصفة", output, StringComparison.Ordinal);
        Assert.Contains("bump", output, StringComparison.Ordinal);
        Assert.Contains("منشورة", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Recipes_command_warns_when_exported_recipe_is_still_suspended()
    {
        string pack = PackWithSuspended("recipe.perf.power_plan_balanced");
        string export = Write("export.json", Export([LabRecipe("recipe.perf.power_plan_balanced", "Approved", 5)]));

        var run = new CliRun(new FakePasswordPrompt());
        Assert.Equal(Cli.ExitOk, run.Run("recipes", "--pack", pack, "--from", export));
        Assert.Contains("تنبيه", run.Out.ToString(), StringComparison.Ordinal);
    }

    public static TheoryData<string> InvalidExports() => new()
    {
        // حالة غير مسموحة داخل الحزمة
        Export([LabRecipe("recipe.perf.power_plan_balanced", "LabPassed")]),
        // نسبة Canary غير مسموحة
        Export([LabRecipe("recipe.perf.power_plan_balanced", "Approved", 10)]),
        // معرّف مكرر
        Export([LabRecipe("recipe.perf.power_plan_balanced", "Active"), LabRecipe("recipe.perf.power_plan_balanced", "Approved", 5)]),
        // قالب بدمج نص
        Export([WithArg(LabRecipe("recipe.perf.disable_startup_user", "Active"), "x{{item.name}}")]),
        // حقل مجهول في جذر ملف التصدير
        "{\"recipes\": [], \"suspendedRecipeIds\": [], \"extra\": 1}",
        // معرّف إيقاف غير صالح
        "{\"recipes\": [], \"suspendedRecipeIds\": [\"../x\"]}",
        "{\"recipes\": []}",
        "not json",
    };

    private static JsonObject WithArg(JsonObject recipe, string value)
    {
        recipe["steps"]![0]!["args"]!["name"] = value;
        return recipe;
    }

    [Theory]
    [MemberData(nameof(InvalidExports))]
    public void Recipes_command_refuses_invalid_recipe(string exportJson)
    {
        string pack = PackWithSuspended();
        byte[] before = File.ReadAllBytes(pack);
        string export = Write("export.json", exportJson);

        var run = new CliRun(new FakePasswordPrompt());
        Assert.Equal(Cli.ExitFailure, run.Run("recipes", "--pack", pack, "--from", export));
        Assert.Equal(before, File.ReadAllBytes(pack)); // لم يُكتب شيء
        Assert.NotEmpty(run.Err.ToString());
    }

    [Fact]
    public void Sign_refuses_empty_recipes_without_flag()
    {
        var keygen = new CliRun(new FakePasswordPrompt(Packs.Password, Packs.Password));
        string keys = _dir.File("keys");
        Assert.Equal(Cli.ExitOk, keygen.Run("keygen", "--out", keys));
        string key = Path.Combine(keys, Cli.PrivateKeyFileName);
        string pack = Write("pack.json", Packs.Valid);
        string sig = _dir.File("pack.sig");

        var prompt = new FakePasswordPrompt(Packs.Password);
        var refused = new CliRun(prompt);
        Assert.Equal(Cli.ExitFailure, refused.Run("sign", "--pack", pack, "--key", key, "--out", sig));
        Assert.False(File.Exists(sig));
        Assert.Equal(0, prompt.Calls); // قبل طلب كلمة المرور
        Assert.Contains(Cli.AllowEmptyRecipesFlag, refused.Err.ToString(), StringComparison.Ordinal);

        var allowed = new CliRun(new FakePasswordPrompt(Packs.Password));
        Assert.Equal(Cli.ExitOk, allowed.Run("sign", "--pack", pack, "--key", key, "--out", sig, Cli.AllowEmptyRecipesFlag));
        Assert.True(File.Exists(sig));

        // حزمة فيها وصفة صالحة تُوقَّع بلا الخيار.
        var withRecipe = JsonNode.Parse(Packs.Valid)!.AsObject();
        withRecipe["recipes"] = new JsonArray(LabRecipe("recipe.perf.power_plan_balanced", "Active"));
        string pack2 = Write("pack2.json", withRecipe.ToJsonString());
        Assert.Equal(Cli.ExitOk, new CliRun(new FakePasswordPrompt(Packs.Password)).Run("sign", "--pack", pack2, "--key", key, "--out", _dir.File("pack2.sig")));
    }

    [Fact]
    public void Sign_refuses_pack_with_invalid_recipe()
    {
        var bad = JsonNode.Parse(Packs.Valid)!.AsObject();
        bad["recipes"] = new JsonArray(LabRecipe("recipe.perf.power_plan_balanced", "Active", 25));
        string pack = Write("pack.json", bad.ToJsonString());

        var prompt = new FakePasswordPrompt(Packs.Password);
        var run = new CliRun(prompt);
        Assert.Equal(Cli.ExitFailure, run.Run("sign", "--pack", pack, "--key", _dir.File("none.pem"), "--out", _dir.File("x.sig")));
        Assert.Equal(0, prompt.Calls);
    }

    [Fact]
    public void Allow_empty_flag_only_for_sign()
    {
        string pack = Write("pack.json", Packs.Valid);
        var run = new CliRun(new FakePasswordPrompt());
        Assert.Equal(Cli.ExitUsage, run.Run("bump", "--pack", pack, Cli.AllowEmptyRecipesFlag));
    }
}
