namespace NeuroFix.Presentation;

/// <summary>وجهة التنقل داخل الواجهة.</summary>
public enum NavTarget
{
    Home,
    Section,
    Assistant,
    Log,
    Settings,
}

/// <summary>عنصر في القائمة الجانبية. <paramref name="Key"/> هو مفتاح نص الواجهة في ملفات resw.</summary>
public sealed record NavItem(string Key, string Glyph, NavTarget Target, string? SectionKey);

/// <summary>قائمة التنقل الثابتة (الترتيب ثابت ومختبَر). لا تعتمد على NeuroFix.Core عمداً.</summary>
public static class NavigationCatalog
{
    public static IReadOnlyList<NavItem> Items { get; } = new NavItem[]
    {
        new("Nav_Home", "", NavTarget.Home, null),
        new("Nav_Performance", "", NavTarget.Section, "Performance"),
        new("Nav_Gaming", "", NavTarget.Section, "Gaming"),
        new("Nav_Network", "", NavTarget.Section, "Network"),
        new("Nav_Hardware", "", NavTarget.Section, "Hardware"),
        new("Nav_Apps", "", NavTarget.Section, "Apps"),
        new("Nav_Updates", "", NavTarget.Section, "Updates"),
        new("Nav_Assistant", "", NavTarget.Assistant, null),
        new("Nav_Log", "", NavTarget.Log, null),
        new("Nav_Settings", "", NavTarget.Settings, null),
    };
}
