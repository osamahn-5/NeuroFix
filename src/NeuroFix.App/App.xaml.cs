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
        var window = new MainWindow();
        _window = window;
        window.Activate();

        var shotsDir = DevScreenshots.TryGetOutputDir();
        var waitDir = DevScreenshots.TryGetWaitDir();
        if (shotsDir is not null)
        {
            window.DispatcherQueue.TryEnqueue(async () => await DevScreenshots.RunAsync(window, shotsDir));
        }
        else if (waitDir is not null)
        {
            window.DispatcherQueue.TryEnqueue(async () => await DevScreenshots.RunAsync(window, waitDir, externalCapture: true));
        }
    }
}
