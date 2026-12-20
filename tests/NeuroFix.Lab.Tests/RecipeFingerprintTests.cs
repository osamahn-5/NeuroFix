using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NeuroFix.Lab;

namespace NeuroFix.Lab.Tests;

/// <summary>
/// المتجه المشترك مع السيرفر (server/test/fingerprint.test.ts): نفس الملف في tests/fixtures/recipe-fingerprint
/// ونفس البصمة المعروفة. المختبر يرفع البايتات التي قرأها حرفياً (لا إعادة تسلسل).
/// </summary>
public sealed class RecipeFingerprintTests
{
    private static string Dir() => Path.Combine(TestData.RepoRoot(), "tests", "fixtures", "recipe-fingerprint");

    private static string Expected() => File.ReadAllText(Path.Combine(Dir(), "expected.sha256")).Trim();

    private static string FixturePath() => Path.Combine(Dir(), "recipe.perf.power_plan_balanced.json");

    [Fact]
    public void Shared_vector_matches_known_sha256()
    {
        var bytes = File.ReadAllBytes(FixturePath());
        Assert.Matches("^[0-9a-f]{64}$", Expected());
        Assert.DoesNotContain((byte)'\r', bytes); // .gitattributes: -text حتى على ويندوز
        Assert.Equal(Expected(), Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Assert.Equal(Expected(), LabRecipeLoader.Load(FixturePath()).DefinitionSha256);
    }

    [Fact]
    public void Uploaded_body_carries_exact_file_bytes()
    {
        var file = LabRecipeLoader.Load(FixturePath());
        var result = new LabRecipeResult(
            file.Recipe.Id,
            file.Recipe.Version,
            file.Definition,
            file.DefinitionSha256,
            new LabComputed("Safe", false, ["perf.set_power_plan"]),
            new LabChecks(LabCheck.Pass, LabCheck.Pass, LabCheck.Pass, LabCheck.Pass, LabCheck.Pass),
            new LabMetric("power.saver_active", 1, 0, "Improved"),
            10,
            null);
        var body = LabResultWriter.Serialize(new LabResultDocument(1, "windows-2025", new string('a', 40), [result]));

        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement.GetProperty("results")[0];
        var definition = r.GetProperty("definition").GetString()!;

        // ما يفكّه السيرفر من الجسم = بايتات الملف نفسها، وبصمته = البصمة المعروفة.
        Assert.Equal(File.ReadAllBytes(FixturePath()), Encoding.UTF8.GetBytes(definition));
        Assert.Equal(Expected(), Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(definition))));
        Assert.Equal(Expected(), r.GetProperty("definitionSha256").GetString());
    }

    [Fact]
    public void Every_lab_recipe_loads_byte_identical()
    {
        foreach (var path in Directory.GetFiles(Path.Combine(TestData.RepoRoot(), "lab", "recipes"), "*.json"))
        {
            var bytes = File.ReadAllBytes(path);
            var file = LabRecipeLoader.Load(path);
            Assert.Equal(bytes, Encoding.UTF8.GetBytes(file.Definition));
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.DefinitionSha256);
            Assert.DoesNotContain((byte)'\r', bytes);
        }
    }

    [Fact]
    public void Bom_or_crlf_changes_are_not_silently_accepted()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nf-fp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var original = File.ReadAllBytes(FixturePath());
            var bomPath = Path.Combine(dir, "recipe.perf.power_plan_balanced.json");
            File.WriteAllBytes(bomPath, [0xEF, 0xBB, 0xBF, .. original]);
            Assert.Throws<InvalidOperationException>(() => LabRecipeLoader.Load(bomPath));

            // CRLF: يُحمّل لكن ببصمة مختلفة (السيرفر يعدّه تعريفاً آخر) — لهذا .gitattributes يمنع التحويل.
            File.WriteAllText(bomPath, Encoding.UTF8.GetString(original).Replace("\n", "\r\n", StringComparison.Ordinal), new UTF8Encoding(false));
            Assert.NotEqual(Expected(), LabRecipeLoader.Load(bomPath).DefinitionSha256);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
