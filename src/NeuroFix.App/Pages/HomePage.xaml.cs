using Microsoft.UI.Xaml.Controls;

namespace NeuroFix.Shell.Pages;

public sealed partial class HomePage : Page
{
    public HomePage()
    {
        InitializeComponent();
        TitleText.Text = Strings.Get("Nav_Home");
        CardText.Text = Strings.Get("Section_ComingSoon");
    }
}
