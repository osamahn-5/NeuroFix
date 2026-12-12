using Microsoft.UI.Xaml.Controls;

namespace NeuroFix.Shell.Pages;

public sealed partial class LogPage : Page
{
    public LogPage()
    {
        InitializeComponent();
        TitleText.Text = Strings.Get("Nav_Log");
        CardText.Text = Strings.Get("Section_ComingSoon");
    }
}
