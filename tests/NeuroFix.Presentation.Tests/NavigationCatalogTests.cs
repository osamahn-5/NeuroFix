namespace NeuroFix.Presentation.Tests;

public class NavigationCatalogTests
{
    [Fact]
    public void Items_are_in_fixed_order()
    {
        string[] expected =
        [
            "Nav_Home", "Nav_Performance", "Nav_Gaming", "Nav_Network", "Nav_Hardware",
            "Nav_Apps", "Nav_Updates", "Nav_Assistant", "Nav_Log", "Nav_Settings",
        ];

        Assert.Equal(expected, NavigationCatalog.Items.Select(i => i.Key).ToArray());
    }

    [Fact]
    public void Six_sections_have_section_keys()
    {
        string[] expected = ["Performance", "Gaming", "Network", "Hardware", "Apps", "Updates"];

        var sections = NavigationCatalog.Items.Where(i => i.Target == NavTarget.Section).ToArray();

        Assert.Equal(expected, sections.Select(i => i.SectionKey).ToArray());
        Assert.All(
            NavigationCatalog.Items.Where(i => i.Target != NavTarget.Section),
            i => Assert.Null(i.SectionKey));
    }
}
