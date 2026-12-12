using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

public sealed partial class PerformancePage : Page
{
    public PerformancePage()
    {
        InitializeComponent();

        TitleText.Text = Strings.Get("Nav_Performance");
        SubtitleText.Text = Format.Bidi(Strings.Get("Perf_Subtitle") + AppServices.DemoSuffix);
        RescanButton.Content = Strings.Get("Perf_Rescan");
        AnalysisTitle.Text = Strings.Get("Perf_Analysis");
        IssuesTitle.Text = Strings.Get("Perf_Issues");

        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        var model = await AppServices.Data.GetPerformanceAsync(CancellationToken.None);

        FixSafeButton.Content = UiKit.Fmt("Perf_FixSafe", model.SafeFixCount);

        MetricsGrid.Children.Clear();
        MetricsGrid.ColumnDefinitions.Clear();
        for (var i = 0; i < model.Metrics.Count; i++)
        {
            MetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var card = BuildMetric(model.Metrics[i]);
            Grid.SetColumn(card, i);
            MetricsGrid.Children.Add(card);
        }

        CausesGrid.Children.Clear();
        CausesGrid.ColumnDefinitions.Clear();
        for (var i = 0; i < model.Causes.Count; i++)
        {
            CausesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var card = BuildCause(i, model.Causes[i]);
            Grid.SetColumn(card, i);
            CausesGrid.Children.Add(card);
        }

        IssuesPanel.Children.Clear();
        for (var i = 0; i < model.Issues.Count; i++)
        {
            IssuesPanel.Children.Add(UiKit.Row(BuildIssue(model.Issues[i]), i == model.Issues.Count - 1));
        }
    }

    private static Border BuildMetric(MetricModel metric)
    {
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(new TextBlock
        {
            Text = Strings.Get(metric.TitleKey),
            FontSize = 13,
            Foreground = UiKit.Res("NeuroMutedBrush"),
        });
        stack.Children.Add(new TextBlock
        {
            Text = Format.Bidi(metric.ValueText),
            FontSize = 26,
            TextWrapping = TextWrapping.WrapWholeWords,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = metric.Tone == Tone.Danger ? UiKit.Res("NeuroRedTextBrush") : UiKit.Res("NeuroTextBrush"),
        });
        stack.Children.Add(UiKit.Bar(metric.Percent, metric.Tone));
        stack.Children.Add(new TextBlock
        {
            Text = Format.Bidi(metric.Caption),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UiKit.Res("NeuroMutedBrush"),
        });

        return new Border
        {
            Background = UiKit.Res("NeuroSurfaceBrush"),
            BorderBrush = metric.Tone == Tone.Danger ? UiKit.Res("NeuroDangerBorderBrush") : UiKit.Res("NeuroBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16),
            Child = stack,
        };
    }

    private static Border BuildCause(int index, CauseModel cause)
    {
        var stack = new StackPanel { Spacing = 8 };
        var ordinal = "Perf_Cause" + Math.Min(index + 1, 3).ToString(System.Globalization.CultureInfo.InvariantCulture);
        stack.Children.Add(new TextBlock
        {
            Text = Strings.Get(ordinal),
            FontSize = 12,
            Foreground = UiKit.Res("NeuroMutedBrush"),
        });
        stack.Children.Add(new TextBlock
        {
            Text = Format.Bidi(cause.Title),
            FontSize = 16,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UiKit.Res("NeuroTextBrush"),
        });
        stack.Children.Add(UiKit.CauseDetails(cause, withColon: false));
        if (cause.IfFixedText is { } ifFixed)
        {
            stack.Children.Add(new TextBlock
            {
                Text = Format.Bidi(Strings.Get("Perf_IfFixed") + ifFixed),
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiKit.Res("NeuroSoftBrush"),
            });
        }

        return new Border
        {
            Background = UiKit.Res("NeuroInsetBrush"),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Child = stack,
        };
    }

    private Grid BuildIssue(IssueModel issue)
    {
        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var pill = UiKit.LevelPill(issue.Level);
        var text = new TextBlock
        {
            Text = Format.Bidi(issue.Text),
            FontSize = 15,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = UiKit.Res("NeuroTextBrush"),
        };
        var button = new Button
        {
            Content = Strings.Get(issue.ActionKey),
            Style = UiKit.Sty("NeuroRowButtonStyle"),
        };
        button.Click += OnFixClick;

        Grid.SetColumn(text, 1);
        Grid.SetColumn(button, 2);
        grid.Children.Add(pill);
        grid.Children.Add(text);
        grid.Children.Add(button);
        return grid;
    }

    private async void OnRescanClick(object sender, RoutedEventArgs e)
    {
        (AppServices.Data as IEngineActions)?.InvalidateScan();
        await LoadAsync();
    }

    private async void OnFixClick(object sender, RoutedEventArgs e) => await PlanFlow.RunAsync(XamlRoot);
}
