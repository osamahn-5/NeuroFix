using Microsoft.UI.Xaml;

namespace NeuroFix.Shell;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        // العربية افتراضية بغض النظر عن لغة ويندوز؛ يجب ضبطها قبل أي تحميل للموارد.
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = "ar-SA";
        InitializeComponent();

        // المحرك الحقيقي افتراضياً؛ --demo يعرض البيانات التوضيحية (للقطات الشاشة مثلاً).
        Pages.AppServices.ConfigureFromCommandLine(Environment.GetCommandLineArgs());
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
