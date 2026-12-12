using Microsoft.UI.Xaml.Controls;

namespace NeuroFix.Shell.Pages;

public sealed partial class AssistantPage : Page
{
    public AssistantPage()
    {
        InitializeComponent();
        TitleText.Text = Strings.Get("Nav_Assistant");
        CardText.Text = Strings.Get("Section_ComingSoon");
    }
}
