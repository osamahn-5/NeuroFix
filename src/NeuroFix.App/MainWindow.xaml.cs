using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NeuroFix.Presentation;
using NeuroFix.Shell.Pages;

namespace NeuroFix.Shell;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        Title = Strings.Get("App_Title");
        RootNav.FlowDirection = Strings.Direction;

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

    private void OnSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem { Tag: NavItem nav })
        {
            return;
        }

        switch (nav.Target)
        {
            case NavTarget.Home:
                ContentFrame.Navigate(typeof(HomePage));
                break;
            case NavTarget.Section:
                ContentFrame.Navigate(typeof(SectionPage), nav);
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
