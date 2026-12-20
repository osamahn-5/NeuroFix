using System.Text.Json;
using System.Text.Json.Nodes;
using NeuroFix.Core.Contracts;
using NeuroFix.Core.Diagnosis;
using NeuroFix.Core.Measurement;
using NeuroFix.Core.Recipes;
using static NeuroFix.Core.Tests.Recipes.RecipeTestData;

namespace NeuroFix.Core.Tests.Recipes;

public class RecipeParserTests
{
    // السبب المتوقع لكل ملف معطوب مشترك (Task 0). الملفات التي فيها status تُفحص كوصفة حزمة.
    private static readonly Dictionary<string, RecipeRejectReason> ExpectedInvalid = new(StringComparer.Ordinal)
    {
        ["active_with_canary.json"] = RecipeRejectReason.BadStatus,
        ["canary_percent_10.json"] = RecipeRejectReason.BadStatus,
        ["duplicate_key.json"] = RecipeRejectReason.Malformed,
        ["empty_brick_id.json"] = RecipeRejectReason.Malformed,
        ["foreach_max_sum_over_20.json"] = RecipeRejectReason.LimitsExceeded,
        ["item_template_outside_foreach.json"] = RecipeRejectReason.BadTemplate,
        ["rollback_policy_maybe.json"] = RecipeRejectReason.Malformed,
        ["template_concat.json"] = RecipeRejectReason.BadTemplate,
        ["threshold_0_9.json"] = RecipeRejectReason.LimitsExceeded,
        ["unknown_field.json"] = RecipeRejectReason.UnknownField,
    };

    private static RecipeRejectReason Parse(string json, bool inPack, out Recipe? recipe)
    {
        using var doc = JsonDocument.Parse(json);
        return RecipeParser.TryParse(doc.RootElement, inPack, out recipe);
    }

    private static JsonObject LabNode(string id = "recipe.perf.disable_startup_user") =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "lab", "recipes", id + ".json")))!.AsObject();

    [Fact]
    public void All_valid_fixtures_parse()
    {
        var files = Directory.GetFiles(Fixture("valid"), "*.json");
        Assert.Equal(6, files.Length);
        foreach (var file in files)
        {
            var inPack = file.EndsWith(".pack-entry.json", StringComparison.Ordinal);
            var recipe = ParseFile(file, inPack);
            if (inPack)
            {
                Assert.Equal(RecipeStatus.Approved, recipe.Status);
                Assert.Equal(25, recipe.CanaryPercent);
            }
            else
            {
                Assert.Equal(RecipeStatus.Proposed, recipe.Status);
                Assert.Null(recipe.CanaryPercent);
                Assert.Equal(Path.GetFileNameWithoutExtension(file), recipe.Id);
            }
        }
    }

    [Fact]
    public void Every_invalid_fixture_rejected()
    {
        var files = Directory.GetFiles(Fixture("invalid"), "*.json");
        Assert.Equal(ExpectedInvalid.Count, files.Length);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var hasStatus = text.Contains("\"status\"", StringComparison.Ordinal);
            var name = Path.GetFileName(file);

            var natural = Parse(text, inPack: hasStatus, out var recipe);
            Assert.True(ExpectedInvalid[name] == natural, name + ": " + natural);
            Assert.Null(recipe);

            // ولا يُقبل في الوضع الآخر أيضاً.
            Assert.NotEqual(RecipeRejectReason.None, Parse(text, inPack: !hasStatus, out _));
        }
    }

    [Fact]
    public void Lab_recipe_maps_all_fields()
    {
        var r = LabRecipe("recipe.perf.disable_startup_user", RecipeStatus.Proposed);

        Assert.Equal(1, r.Version);
        Assert.Equal(["perf.startup_heavy"], r.ProblemIds);
        Assert.Empty(r.Preconditions);
        Assert.Equal(2, r.Steps.Count);
        Assert.Equal("perf.disable_startup", r.Steps[0].BrickId);
        Assert.Equal("{{item.name}}", r.Steps[0].Args["name"]);
        Assert.Equal("startup.item", r.Steps[0].ForEach!.EvidenceKind);
        Assert.Equal(10, r.Steps[0].ForEach!.Max);
        Assert.Equal(new RecipeCondition("location", Op.Eq, "HKCU_Run"), r.Steps[0].ForEach!.Where[2]);
        Assert.Equal(new RecipeVerify("startup.enabled_count", Direction.LowerIsBetter, 0.1), r.Verify);
        Assert.Equal(RollbackPolicy.Auto, r.RollbackPolicy);
        Assert.Equal(19045, r.Applicability.MinWindowsBuild);
        Assert.Null(r.Applicability.MaxWindowsBuild);
        Assert.Equal(["x64"], r.Applicability.Arch);
    }

    [Theory]
    [InlineData("\"Active\"", null, true)]
    [InlineData("\"Approved\"", "5", true)]
    [InlineData("\"Approved\"", "100", true)]
    [InlineData("\"Approved\"", null, false)]
    [InlineData("\"Approved\"", "0", false)]
    [InlineData("\"Proposed\"", null, false)]
    [InlineData("\"LabPassed\"", null, false)]
    [InlineData("\"active\"", null, false)]
    [InlineData(null, null, false)]
    public void Pack_status_rules(string? status, string? canary, bool ok)
    {
        var node = LabNode();
        if (status is not null)
        {
            node["status"] = JsonNode.Parse(status);
        }

        if (canary is not null)
        {
            node["canaryPercent"] = JsonNode.Parse(canary);
        }

        var reason = Parse(node.ToJsonString(), inPack: true, out var recipe);
        Assert.Equal(ok ? RecipeRejectReason.None : RecipeRejectReason.BadStatus, reason);
        Assert.Equal(ok, recipe is not null);
    }

    [Theory]
    [InlineData("{{evidence.temp.size.bytes}}", true)]
    [InlineData("{{item.name}}", true)]
    [InlineData("{{ item.name }}", false)]
    [InlineData("{{item.name}}{{item.name}}", false)]
    [InlineData("{{item.}}", false)]
    [InlineData("{{evidence.bytes}}", false)]
    [InlineData("{{other.name}}", false)]
    [InlineData("C:\\{{item.name}}", false)]
    [InlineData("a}}", false)]
    [InlineData("plain", true)]
    public void Template_shapes(string value, bool ok)
    {
        var node = LabNode();
        node["steps"]![0]!["args"]!["name"] = value;

        var reason = Parse(node.ToJsonString(), inPack: false, out _);
        Assert.Equal(ok ? RecipeRejectReason.None : RecipeRejectReason.BadTemplate, reason);
    }

    [Theory]
    [InlineData("id", "\"recipe.perf\"")]
    [InlineData("id", "\"Recipe.perf.x\"")]
    [InlineData("version", "0")]
    [InlineData("version", "1.5")]
    [InlineData("problemIds", "[]")]
    [InlineData("titleAr", "\"  \"")]
    [InlineData("steps", "[]")]
    [InlineData("rollbackPolicy", "\"Auto\"")]
    [InlineData("preconditions", "{}")]
    public void Bad_values_rejected(string field, string json)
    {
        var node = LabNode();
        node[field] = JsonNode.Parse(json);

        Assert.NotEqual(RecipeRejectReason.None, Parse(node.ToJsonString(), inPack: false, out var recipe));
        Assert.Null(recipe);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://example.com")]
    [InlineData("https://exa mple.com")]
    public void Source_url_must_be_https(string url)
    {
        var node = LabNode();
        node["provenance"]!["sources"]![0]!["url"] = url;

        Assert.NotEqual(RecipeRejectReason.None, Parse(node.ToJsonString(), inPack: false, out _));
    }

    [Fact]
    public void Unknown_field_rejected_at_any_level()
    {
        var node = LabNode();
        node["steps"]![0]!["forEach"]!["extra"] = 1;
        Assert.Equal(RecipeRejectReason.UnknownField, Parse(node.ToJsonString(), inPack: false, out _));

        node = LabNode();
        node["verify"]!["extra"] = 1;
        Assert.Equal(RecipeRejectReason.UnknownField, Parse(node.ToJsonString(), inPack: false, out _));
    }

    [Fact]
    public void Too_long_title_is_limits_exceeded()
    {
        var node = LabNode();
        node["titleAr"] = new string('ا', 121);
        Assert.Equal(RecipeRejectReason.LimitsExceeded, Parse(node.ToJsonString(), inPack: false, out _));
    }

    [Fact]
    public void Non_object_is_malformed()
    {
        Assert.Equal(RecipeRejectReason.Malformed, Parse("[]", inPack: false, out _));
        Assert.Equal(RecipeRejectReason.Malformed, Parse("\"x\"", inPack: true, out _));
    }
}
