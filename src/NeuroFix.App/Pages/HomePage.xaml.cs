using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

public sealed partial class HomePage : Page
{
    public HomePage()
    {
        InitializeComponent();

        GreetingText.Text = Strings.Get("Home_Greeting");
        ScanButton.Content = Strings.Get("Home_ScanNow");
        ScoreOfText.Text = Strings.Get("Home_ScoreOf");
        IssuesLabel.Text = Strings.Get("Home_Issues");
        CriticalLabel.Text = Strings.Get("Home_Critical");
        SafeLabel.Text = Strings.Get("Home_SafeFixes");
        QuickTitle.Text = Strings.Get("Home_QuickActions");
        QuickSmartFix.Content = Strings.Get("Quick_SmartFix");
        QuickGaming.Content = Strings.Get("Quick_Gaming");
        QuickNetwork.Content = Strings.Get("Quick_Network");
        QuickAssistant.Content = Strings.Get("Quick_Assistant");
        CauseHeading.Text = Strings.Get("Home_TopCause");
        ViewPlanButton.Content = Strings.Get("Home_ViewPlan");
        DetailsButton.Content = Strings.Get("Home_Details");
        RecentTitle.Text = Strings.Get("Home_Recent");
        CauseCard.Visibility = Visibility.Collapsed;

        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var model = await AppServices.Data.GetHomeAsync(CancellationToken.None);
        var health = model.Health;
        var now = DateTimeOffset.Now;

        SubtitleText.Text = Strings.Get("Home_LastScan")
            + Format.Relative(health.LastScan, now)
            + AppServices.DemoSuffix;

        ScoreText.Text = health.Score.ToString(System.Globalization.CultureInfo.InvariantCulture);
        UiKit.SetRingArc(RingArc, health.Score, health.Tone);
        var band = Strings.Get(health.BandKey);
        StatusText.Text = Strings.Get("Home_Status") + band;
        BandPillHost.Content = UiKit.Pill(band, health.Tone, 13);
        IssuesValue.Text = health.Issues.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CriticalValue.Text = health.Critical.ToString(System.Globalization.CultureInfo.InvariantCulture);
        SafeValue.Text = health.SafeFixes.ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (model.TopCause is { } cause)
        {
            CauseCard.Visibility = Visibility.Visible;
            CauseSection.Text = model.TopCauseSectionKey is { } key ? Strings.Get("Nav_" + key) : string.Empty;
            CauseTitle.Text = cause.Title;
            CauseDetailsHost.Content = UiKit.CauseDetails(cause, withColon: true);
            CauseBar.Value = cause.Confidence * 100;
            CauseAction.Text = Strings.Get("Cause_Action") + cause.ActionText;
        }

        ChangesPanel.Children.Clear();
        for (var i = 0; i < model.Changes.Count; i++)
        {
            ChangesPanel.Children.Add(UiKit.Row(BuildChange(model.Changes[i]), i == model.Changes.Count - 1));
        }
    }

    private static Grid BuildChange(ChangeModel change)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var when = UiKit.Text(change.WhenText, "NeuroCaptionStyle");
        when.Foreground = UiKit.Res("NeuroMutedBrush");
        var what = UiKit.Text(change.Text, "NeuroBodyStyle");
        Grid.SetColumn(what, 1);
        grid.Children.Add(when);
        grid.Children.Add(what);
        return grid;
    }

    private async void OnScanClick(object sender, RoutedEventArgs e)
    {
        (AppServices.Data as IEngineActions)?.InvalidateScan();
        await LoadAsync();
    }

    private async void OnSmartFixClick(object sender, RoutedEventArgs e) => await PlanFlow.RunAsync(XamlRoot);

    private void OnDetailsClick(object sender, RoutedEventArgs e) =>
        AppServices.Window?.NavigateTo(NavTarget.Section, "Performance");

    private void OnQuickGamingClick(object sender, RoutedEventArgs e) =>
        AppServices.Window?.NavigateTo(NavTarget.Section, "Gaming");

    private void OnQuickNetworkClick(object sender, RoutedEventArgs e) =>
        AppServices.Window?.NavigateTo(NavTarget.Section, "Network");

    private void OnQuickAssistantClick(object sender, RoutedEventArgs e) =>
        AppServices.Window?.NavigateTo(NavTarget.Assistant, null);
}
