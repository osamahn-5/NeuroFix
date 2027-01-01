using System.Text.Json;
using System.Text.RegularExpressions;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Execution;

namespace NeuroFix.Core.Tests.Contracts;

/// <summary>
/// عقود م3 (Task 0): شكل <see cref="FixPlan"/> مع <c>RecipeId</c>، وغلاف رفع الصلاحيات، وملفات الوصفات الخمس.
/// </summary>
public partial class RecipeContractTests
{
    private const string RequestId = "0123456789abcdef0123456789abcdef";

    private static readonly string[] ExpectedIds =
    [
        "recipe.perf.clean_system_temp",
        "recipe.perf.clean_user_temp",
        "recipe.perf.disable_startup_machine",
        "recipe.perf.disable_startup_user",
        "recipe.perf.power_plan_balanced",
        "recipe.repair.audio_service",
        "recipe.repair.clock_resync",
        "recipe.repair.installer_service",
        "recipe.repair.print_queue",
        "recipe.repair.print_service",
        "recipe.repair.time_service",
        "recipe.repair.update_components",
        "recipe.repair.update_services",
    ];

    private static readonly string[] TopLevelKeys =
    [
        "id", "version", "problemIds", "titleAr", "explanationAr", "risksAr",
        "preconditions", "steps", "verify", "rollbackPolicy", "applicability", "provenance",
    ];

    private static readonly string[] RollbackValues = ["auto", "ask", "none"];

    [GeneratedRegex("\\Arecipe(\\.[a-z0-9_]+){2,4}\\z")]
    private static partial Regex IdShape();

    private static FixPlan SamplePlan(string? recipeId = null)
    {
        var args = new Dictionary<string, string>(StringComparer.Ordinal) { ["scope"] = "windows_temp" };
        return new FixPlan("plan-1", [new FixStep("perf.clean_system_temp", args)], "cause.disk_full", recipeId);
    }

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

    [Fact]
    public void FixPlan_without_recipe_id_keeps_old_shape()
    {
        var plan = new FixPlan("p", [], "k");
        Assert.Null(plan.RecipeId);

        // شكل JSON القديم حرفياً: لا يظهر recipeId إن كان null.
        var json = ElevationEnvelope.Serialize(new ElevationRequest(1, SamplePlan(), RequestId));
        Assert.Equal(
            "{\"version\":1,\"plan\":{\"id\":\"plan-1\",\"steps\":[{\"brickId\":\"perf.clean_system_temp\"," +
            "\"args\":{\"scope\":\"windows_temp\"}}],\"reasonKey\":\"cause.disk_full\"},\"requestId\":\"" + RequestId + "\"}",
            json);

        var back = ElevationEnvelope.TryDeserialize(json);
        Assert.NotNull(back);
        Assert.Null(back.Plan.RecipeId);
    }

    [Fact]
    public void Elevation_envelope_roundtrips_plan_with_recipe_id()
    {
        var json = ElevationEnvelope.Serialize(new ElevationRequest(1, SamplePlan("recipe.perf.clean_system_temp"), RequestId));
        Assert.Contains("\"recipeId\":\"recipe.perf.clean_system_temp\"", json, StringComparison.Ordinal);

        var back = ElevationEnvelope.TryDeserialize(json);
        Assert.NotNull(back);
        Assert.Equal("recipe.perf.clean_system_temp", back.Plan.RecipeId);
        Assert.Equal("plan-1", back.Plan.Id);
        Assert.Single(back.Plan.Steps);

        // null صريح مقبول كذلك.
        var explicitNull = json.Replace("\"recipe.perf.clean_system_temp\"}", "null}", StringComparison.Ordinal);
        Assert.NotEqual(json, explicitNull);
        Assert.Null(ElevationEnvelope.TryDeserialize(explicitNull)!.Plan.RecipeId);
    }

    [Theory]
    [InlineData("recipe.perf")] // جزءان فقط
    [InlineData("recipe.a.b.c.d.e")] // أكثر من 4 أجزاء
    [InlineData("Recipe.perf.x")]
    [InlineData("recipe.perf.X")]
    [InlineData("recipe.perf..x")]
    [InlineData("recipe.perf.x;y")]
    [InlineData("recipe.perf.x\n")]
    [InlineData("")]
    public void Elevation_envelope_rejects_malformed_recipe_id(string recipeId)
    {
        var json = ElevationEnvelope.Serialize(new ElevationRequest(1, SamplePlan("recipe.perf.placeholder"), RequestId));
        var tampered = json.Replace("recipe.perf.placeholder", JsonEncodedText.Encode(recipeId).ToString(), StringComparison.Ordinal);
        Assert.Null(ElevationEnvelope.TryDeserialize(tampered));
    }

    [Fact]
    public void Elevation_envelope_rejects_recipe_id_over_80_chars()
    {
        var ok = "recipe.p." + new string('a', 71); // 80
        var tooLong = ok + "a"; // 81
        Assert.Equal(80, ok.Length);
        Assert.NotNull(ElevationEnvelope.TryDeserialize(ElevationEnvelope.Serialize(new ElevationRequest(1, SamplePlan(ok), RequestId))));
        Assert.Null(ElevationEnvelope.TryDeserialize(ElevationEnvelope.Serialize(new ElevationRequest(1, SamplePlan(tooLong), RequestId))));
    }

    [Theory]
    [InlineData("\"reasonKey\":\"cause.disk_full\"", "\"reasonKey\":\"cause.disk_full\",\"recipeID\":\"recipe.perf.x\"")]
    [InlineData("\"reasonKey\":\"cause.disk_full\"", "\"reasonKey\":\"cause.disk_full\",\"recipe\":\"recipe.perf.x\"")]
    [InlineData("\"reasonKey\":\"cause.disk_full\"", "\"reasonKey\":\"cause.disk_full\",\"recipeId\":\"recipe.perf.x\",\"recipeId\":\"recipe.perf.y\"")]
    [InlineData("\"requestId\":", "\"extra\":1,\"requestId\":")]
    [InlineData("\"recipeId\":\"recipe.perf.x\"", "\"recipeId\":\"recipe.perf.x\",\"level\":\"Safe\"")]
    public void Elevation_envelope_rejects_unknown_field_still(string find, string replace)
    {
        var baseJson = ElevationEnvelope.Serialize(new ElevationRequest(1, SamplePlan(), RequestId));
        if (find.Contains("recipeId", StringComparison.Ordinal))
        {
            baseJson = ElevationEnvelope.Serialize(new ElevationRequest(1, SamplePlan("recipe.perf.x"), RequestId));
        }

        Assert.NotNull(ElevationEnvelope.TryDeserialize(baseJson));
        var tampered = baseJson.Replace(find, replace, StringComparison.Ordinal);
        Assert.NotEqual(baseJson, tampered);
        Assert.Null(ElevationEnvelope.TryDeserialize(tampered));
    }

    [Fact]
    public void Lab_recipes_exist_with_contract_ids()
    {
        var dir = Path.Combine(RepoRoot(), "lab", "recipes");
        var files = Directory.GetFiles(dir, "*.json").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        Assert.Equal(ExpectedIds, files.Select(f => Path.GetFileNameWithoutExtension(f)!).ToArray());

        foreach (var file in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { AllowTrailingCommas = false });
            var root = doc.RootElement;

            // نفس المفاتيح بالضبط: لا ناقص ولا زائد (status/canaryPercent داخل pack.json فقط).
            var keys = root.EnumerateObject().Select(p => p.Name).ToArray();
            Assert.Equal(TopLevelKeys.Order(StringComparer.Ordinal), keys.Order(StringComparer.Ordinal));
            Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());

            var id = root.GetProperty("id").GetString()!;
            Assert.Equal(Path.GetFileNameWithoutExtension(file), id);
            Assert.Matches(IdShape(), id);
            Assert.True(id.Length <= 80);
            // وصفة تغيّر تعريفها بعد رفعها للمختبر ترفع إصدارها (السيرفر يرفض تعريفاً مختلفاً بالإصدار نفسه).
            Assert.InRange(root.GetProperty("version").GetInt32(), 1, 100);

            var problems = root.GetProperty("problemIds").EnumerateArray().Select(e => e.GetString()!).ToArray();
            Assert.InRange(problems.Length, 1, 10);
            Assert.All(problems, p => Assert.Matches("\\A(perf|repair)\\.", p));

            AssertText(root, "titleAr", 120);
            AssertText(root, "explanationAr", 2000);
            AssertText(root, "risksAr", 1000);

            Assert.InRange(root.GetProperty("preconditions").GetArrayLength(), 0, 10);

            var steps = root.GetProperty("steps").EnumerateArray().ToArray();
            Assert.InRange(steps.Length, 1, 20);
            var expanded = 0;
            foreach (var step in steps)
            {
                Assert.False(string.IsNullOrEmpty(step.GetProperty("brickId").GetString()));
                var hasForEach = step.TryGetProperty("forEach", out var forEach);
                expanded += hasForEach ? forEach.GetProperty("max").GetInt32() : 1;
                foreach (var arg in step.GetProperty("args").EnumerateObject())
                {
                    var v = arg.Value.GetString()!;
                    if (v.Contains("{{", StringComparison.Ordinal))
                    {
                        Assert.True(hasForEach);
                        Assert.Matches("\\A\\{\\{item\\.[A-Za-z][A-Za-z0-9_.]{0,40}\\}\\}\\z", v);
                    }
                }
            }

            Assert.True(expanded <= 20);

            var verify = root.GetProperty("verify");
            Assert.Equal("LowerIsBetter", verify.GetProperty("direction").GetString());
            Assert.Equal(0.10, verify.GetProperty("threshold").GetDouble());

            Assert.Contains(root.GetProperty("rollbackPolicy").GetString()!, RollbackValues);

            var app = root.GetProperty("applicability");
            Assert.Equal(19045, app.GetProperty("minWindowsBuild").GetInt32());
            Assert.Equal(JsonValueKind.Null, app.GetProperty("maxWindowsBuild").ValueKind);
            Assert.Equal("x64", Assert.Single(app.GetProperty("arch").EnumerateArray().ToArray()).GetString());
            Assert.Equal(0, app.GetProperty("excludeBuilds").GetArrayLength());

            // وصفات الأداء مصدرها لبنة مراجعة داخلياً؛ وصفات الإصلاحات الشائعة مصدرها وثائق مايكروسوفت الرسمية (ر1) بروابط https.
            var sources = root.GetProperty("provenance").GetProperty("sources").EnumerateArray().ToArray();
            Assert.NotEmpty(sources);
            var expectedKind = id.StartsWith("recipe.perf.", StringComparison.Ordinal) ? "internal" : "r1";
            Assert.All(sources, s => Assert.Equal(expectedKind, s.GetProperty("kind").GetString()));
            if (expectedKind == "r1")
            {
                Assert.All(sources, s => Assert.Matches("\\Ahttps://(learn|support)\\.microsoft\\.com/", s.GetProperty("url").GetString()!));
            }
        }
    }

    [Theory]
    [InlineData("recipe.perf.clean_user_temp", "temp.user_mb", "none", "perf.clean_temp")]
    [InlineData("recipe.perf.clean_system_temp", "temp.system_mb", "none", "perf.clean_system_temp,perf.clean_system_temp")]
    [InlineData("recipe.perf.disable_startup_user", "startup.enabled_count", "auto", "perf.disable_startup,perf.disable_startup")]
    [InlineData("recipe.perf.disable_startup_machine", "startup.enabled_count", "auto", "perf.disable_startup_machine")]
    [InlineData("recipe.perf.power_plan_balanced", "power.saver_active", "auto", "perf.set_power_plan")]
    public void Lab_recipe_matches_contract_table(string id, string metric, string rollback, string bricks)
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "lab", "recipes", id + ".json"));
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        Assert.Equal(metric, root.GetProperty("verify").GetProperty("metric").GetString());
        Assert.Equal(rollback, root.GetProperty("rollbackPolicy").GetString());
        var actual = string.Join(',', root.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("brickId").GetString()));
        Assert.Equal(bricks, actual);

        // نسخة الاختبار الصالحة مطابقة بايتاً ببايت لملف المختبر.
        var fixture = File.ReadAllText(Path.Combine(RepoRoot(), "tests", "fixtures", "recipes", "valid", id + ".json"));
        Assert.Equal(text, fixture);
    }

    [Fact]
    public void Recipe_fixtures_exist_for_every_invalid_case()
    {
        var dir = Path.Combine(RepoRoot(), "tests", "fixtures", "recipes", "invalid");
        var names = Directory.GetFiles(dir, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!).ToHashSet(StringComparer.Ordinal);
        string[] expected =
        [
            "unknown_field", "duplicate_key", "template_concat", "item_template_outside_foreach", "canary_percent_10",
            "active_with_canary", "threshold_0_9", "foreach_max_sum_over_20", "empty_brick_id", "rollback_policy_maybe",
        ];
        Assert.All(expected, n => Assert.Contains(n, names));
    }

    private static void AssertText(JsonElement root, string name, int max)
    {
        var s = root.GetProperty(name).GetString();
        Assert.False(string.IsNullOrWhiteSpace(s));
        Assert.True(s!.Length <= max, name);
    }
}
