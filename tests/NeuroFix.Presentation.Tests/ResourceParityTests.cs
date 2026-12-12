using System.Xml.Linq;

namespace NeuroFix.Presentation.Tests;

public class ResourceParityTests
{
    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "NeuroFix.slnx")))
        {
            dir = dir.Parent;
        }

        // لا نعتمد على تعليقات nullability في Assert.NotNull؛ فشل صريح إن لم نجد جذر المستودع.
        return dir?.FullName
            ?? throw new InvalidOperationException("لم يُعثر على NeuroFix.slnx فوق مجلد الاختبار.");
    }

    internal static Dictionary<string, string> Load(string language)
    {
        var path = Path.Combine(RepoRoot(), "src", "NeuroFix.App", "Strings", language, "Resources.resw");
        Assert.True(File.Exists(path), $"ملف الموارد غير موجود: {path}");

        return XDocument.Load(path).Root!
            .Elements("data")
            .ToDictionary(
                e => (string)e.Attribute("name")!,
                e => (string?)e.Element("value") ?? string.Empty,
                StringComparer.Ordinal);
    }

    [Fact]
    public void Every_key_exists_in_both_languages()
    {
        var ar = Load("ar-SA");
        var en = Load("en-US");

        Assert.Empty(ar.Keys.Except(en.Keys, StringComparer.Ordinal));
        Assert.Empty(en.Keys.Except(ar.Keys, StringComparer.Ordinal));
    }

    [Fact]
    public void Every_nav_key_has_arabic_text()
    {
        var ar = Load("ar-SA");

        foreach (var item in NavigationCatalog.Items)
        {
            Assert.True(ar.TryGetValue(item.Key, out var text), $"مفتاح ناقص: {item.Key}");
            Assert.False(string.IsNullOrWhiteSpace(text), $"نص فارغ: {item.Key}");
        }

        Assert.False(string.IsNullOrWhiteSpace(ar["Section_ComingSoon"]));
        Assert.False(string.IsNullOrWhiteSpace(ar["App_Title"]));
    }
}
