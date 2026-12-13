using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NeuroFix.Cloud;

namespace NeuroFix.Shell.Pages;

public sealed partial class SettingsPage : Page
{
    private const int FieldCount = 9;

    /// <summary>موافقة مشاركة النتائج المجهولة (مطفأة افتراضياً)؛ تُحفظ في مجلد بيانات التطبيق. Task F يربط القياس بنفس الكائن.</summary>
    internal static IConsentStore Consent { get; } = new FileConsentStore(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify),
        "NeuroFix",
        "cloud"));

    private readonly IConsentStore _consent = Consent;
    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();

        TitleText.Text = Strings.Get("Nav_Settings");
        PrivacyTitle.Text = Strings.Get("Settings_Privacy_Title");
        TelemetryToggle.Header = Strings.Get("Settings_Telemetry_Toggle");
        TelemetryToggle.OnContent = Strings.Get("Settings_Telemetry_On");
        TelemetryToggle.OffContent = Strings.Get("Settings_Telemetry_Off");
        TelemetryToggle.IsOn = _consent.TelemetryEnabled;
        TelemetryHint.Text = Strings.Get("Settings_Telemetry_Hint");
        DetailsButton.Content = Strings.Get("Settings_Telemetry_Details");
        _loading = false;
    }

    private void OnTelemetryToggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        _consent.TelemetryEnabled = TelemetryToggle.IsOn;
    }

    private async void OnDetailsClick(object sender, RoutedEventArgs e)
    {
        var list = new StackPanel { Spacing = 8 };
        list.Children.Add(UiKit.Text(Strings.Get("Settings_Telemetry_Intro"), "NeuroBodyStyle"));
        for (var i = 1; i <= FieldCount; i++)
        {
            list.Children.Add(UiKit.Text("• " + Strings.Get("Settings_Telemetry_F" + i.ToString(System.Globalization.CultureInfo.InvariantCulture)), "NeuroCaptionStyle"));
        }

        list.Children.Add(UiKit.Text(Strings.Get("Settings_Telemetry_Never"), "NeuroBodyStyle"));

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            FlowDirection = Strings.Direction,
            Title = Strings.Get("Settings_Telemetry_DialogTitle"),
            CloseButtonText = Strings.Get("Settings_Telemetry_Close"),
            Content = new ScrollViewer { Content = list, MaxHeight = 420 },
        };
        _ = await dialog.ShowAsync();
    }
}
