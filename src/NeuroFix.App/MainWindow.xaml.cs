using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NeuroFix.Presentation;
using NeuroFix.Shell.Pages;

namespace NeuroFix.Shell;

public sealed partial class MainWindow : Window
{
    // أثناء عرض النتيجة نحدد عنصر «الأداء» دون أن نعيد التنقل إلى صفحته.
    private bool _suppressNavigation;

    public MainWindow()
    {
        InitializeComponent();
        Title = Strings.Get("App_Title");
        BrandText.Text = Strings.Get("App_Title");
        RootNav.FlowDirection = Strings.Direction;
        AppServices.Window = this;

        foreach (var item in NavigationCatalog.Items)
        {
            RootNav.MenuItems.Add(new NavigationViewItem
            {
                Content = Strings.Get(item.Key),
                Icon = new FontIcon { Glyph = item.Glyph },
                Tag = item,
            });
        }

        RootNav.SelectedItem = RootNav.MenuItems[0];
    }

    internal NavigationView NavigationRoot => RootNav;

    internal Frame PageFrame => ContentFrame;

    /// <summary>ينتقل إلى عنصر من <see cref="NavigationCatalog"/> (مع تحديده في القائمة الجانبية).</summary>
    /// <summary>ينتقل إلى عنصر من <see cref="NavigationCatalog"/> (مع تحديده في القائمة الجانبية).</summary>
    public void NavigateTo(NavTarget target, string? sectionKey)
    {
        var match = RootNav.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag is NavItem nav && nav.Target == target && nav.SectionKey == sectionKey);
        if (match is null)
        {
            return;
        }

        if (ReferenceEquals(RootNav.SelectedItem, match))
        {
            Navigate((NavItem)match.Tag);
        }
        else
        {
            RootNav.SelectedItem = match;
        }
    }

    /// <summary>يعرض شاشة النتيجة ويُبقي «الأداء والتخزين» محدداً في القائمة.</summary>
    public void ShowResult(ResultModel result)
    {
        var perf = RootNav.MenuItems
            .OfType<NavigationViewItem>()
            .FirstOrDefault(i => i.Tag is NavItem { SectionKey: "Performance" });
        if (perf is not null && !ReferenceEquals(RootNav.SelectedItem, perf))
        {
            _suppressNavigation = true;
            RootNav.SelectedItem = perf;
            _suppressNavigation = false;
        }

        ContentFrame.Navigate(typeof(ResultPage), result);
    }

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavigation || args.SelectedItem is not NavigationViewItem { Tag: NavItem nav })
        {
            return;
        }

        Navigate(nav);
    }

    // النقر على العنصر المحدد أصلاً لا يطلق SelectionChanged؛ نعيد التنقل ليخرج المستخدم من شاشة النتيجة مثلاً.
    private void OnItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is NavigationViewItem { Tag: NavItem nav } container
            && ReferenceEquals(sender.SelectedItem, container))
        {
            Navigate(nav);
        }
    }

    private void Navigate(NavItem nav)
    {
        switch (nav.Target)
        {
            case NavTarget.Home:
                ContentFrame.Navigate(typeof(HomePage));
                break;
            case NavTarget.Section:
                ContentFrame.Navigate(nav.SectionKey == "Performance" ? typeof(PerformancePage) : typeof(SectionPage), nav);
                break;
            case NavTarget.Assistant:
                ContentFrame.Navigate(typeof(AssistantPage));
                break;
            case NavTarget.Log:
                ContentFrame.Navigate(typeof(LogPage));
                break;
            case NavTarget.Settings:
                ContentFrame.Navigate(typeof(SettingsPage));
                break;
        }
    }
}
