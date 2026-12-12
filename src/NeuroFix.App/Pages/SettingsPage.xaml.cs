using Microsoft.UI.Xaml.Controls;

namespace NeuroFix.Shell.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage()
    {
        InitializeComponent();
        TitleText.Text = Strings.Get("Nav_Settings");
        CardText.Text = Strings.Get("Section_ComingSoon");
    }
}
