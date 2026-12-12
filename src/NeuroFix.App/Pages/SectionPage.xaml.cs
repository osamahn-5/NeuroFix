using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

public sealed partial class SectionPage : Page
{
    public SectionPage()
    {
        InitializeComponent();
        CardText.Text = Strings.Get("Section_ComingSoon");
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnNavigatedTo(e);
        if (e.Parameter is NavItem nav)
        {
            TitleText.Text = Strings.Get(nav.Key);
        }
    }
}
