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
    // الأيقونات رموز من خط Segoe Fluent Icons مكتوبة بصيغة \u لأنها غير مرئية في المحرر.
    // Array.AsReadOnly يمنع تعديل القائمة عبر تحويلها إلى مصفوفة.
    public static IReadOnlyList<NavItem> Items { get; } = Array.AsReadOnly(new NavItem[]
    {
        new("Nav_Home", "\uE80F", NavTarget.Home, null),
        new("Nav_Performance", "\uE9D9", NavTarget.Section, "Performance"),
        new("Nav_Gaming", "\uE7FC", NavTarget.Section, "Gaming"),
        new("Nav_Network", "\uE839", NavTarget.Section, "Network"),
        new("Nav_Hardware", "\uE950", NavTarget.Section, "Hardware"),
        new("Nav_Apps", "\uE71D", NavTarget.Section, "Apps"),
        new("Nav_Updates", "\uE895", NavTarget.Section, "Updates"),
        new("Nav_Assistant", "\uE8BD", NavTarget.Assistant, null),
        new("Nav_Log", "\uE81C", NavTarget.Log, null),
        new("Nav_Settings", "\uE713", NavTarget.Settings, null),
    });
}
