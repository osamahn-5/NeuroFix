using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

public sealed partial class ResultPage : Page
{
    private string? _planId;

    public ResultPage()
    {
        InitializeComponent();

        DoneTitle.Text = Strings.Get("Result_Done");
        HomeButton.Content = Strings.Get("Result_Home");
        UndoAllButton.Content = Strings.Get("Result_UndoAll");
        LogButton.Content = Strings.Get("Result_ViewLog");
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnNavigatedTo(e);
        if (e.Parameter is ResultModel model)
        {
            Render(model);
        }
    }

    private void Render(ResultModel model)
    {
        _planId = model.PlanId;

        // مع المحرك الحقيقي: لا تراجع بلا خطة منفّذة (التجربة الجافة مثلاً).
        UndoAllButton.IsEnabled = AppServices.IsDemo || _planId is not null;
        TitleText.Text = Format.Bidi(model.Title);
        SubtitleText.Text = Format.Bidi(model.Subtitle);

        MetricsGrid.Children.Clear();
        MetricsGrid.ColumnDefinitions.Clear();
        for (var i = 0; i < model.Metrics.Count; i++)
        {
            MetricsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var card = BuildMetric(model.Metrics[i]);
            Grid.SetColumn(card, i);
            MetricsGrid.Children.Add(card);
        }

        StepsPanel.Children.Clear();
        for (var i = 0; i < model.Steps.Count; i++)
        {
            StepsPanel.Children.Add(UiKit.Row(BuildStep(model.Steps[i]), i == model.Steps.Count - 1));
        }
    }

    private static Grid BuildMetric(ResultMetricModel metric)
    {
        var stack = new StackPanel { Spacing = 10, Padding = new Thickness(20) };
        stack.Children.Add(new TextBlock
        {
            Text = Strings.Get(metric.TitleKey),
            FontSize = 14,
            Foreground = UiKit.Res("NeuroMutedBrush"),
        });

        var values = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        if (metric.Pending)
        {
            // لا نعرض رقم «بعد» لم يُقس فعلاً: نكتفي بالقيمة الحالية مع «بانتظار القياس».
            values.Children.Add(new TextBlock
            {
                Text = Format.Bidi(metric.BeforeText),
                FontSize = 30,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = UiKit.Res("NeuroTextBrush"),
            });
            values.Children.Add(new TextBlock
            {
                Text = Strings.Get("Result_Pending"),
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 6),
                Foreground = UiKit.Res("NeuroAmberBrush"),
            });
        }
        else
        {
            values.Children.Add(new TextBlock
            {
                Text = Format.Bidi(metric.BeforeText),
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = UiKit.Res("NeuroMutedBrush"),
            });
            values.Children.Add(new TextBlock
            {
                Text = "←",
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = UiKit.Res("NeuroMutedBrush"),
            });
            values.Children.Add(new TextBlock
            {
                Text = Format.Bidi(metric.AfterText),
                FontSize = 30,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = UiKit.Res("NeuroGreenBrush"),
            });
        }

        stack.Children.Add(values);
        stack.Children.Add(UiKit.Text(metric.Caption, "NeuroCaptionStyle"));

        var host = new Grid();
        if (metric.Pending)
        {
            // إطار متقطع للبطاقة التي تنتظر قياساً (كما في التصميم).
            host.Children.Add(new Rectangle
            {
                RadiusX = 16,
                RadiusY = 16,
                Fill = UiKit.Res("NeuroSurfaceBrush"),
                Stroke = UiKit.Res("NeuroOutlineBrush"),
                StrokeThickness = 1,
                StrokeDashArray = new DoubleCollection { 4, 4 },
            });
        }
        else
        {
            host.Children.Add(new Border
            {
                Background = UiKit.Res("NeuroSurfaceBrush"),
                BorderBrush = UiKit.Res("NeuroBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
            });
        }

        host.Children.Add(stack);
        return host;
    }

    private Grid BuildStep(ResultStepModel step)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new TextBlock
        {
            Text = step.Succeeded ? "✓" : "✕",
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = step.Succeeded ? UiKit.Res("NeuroGreenBrush") : UiKit.Res("NeuroMutedBrush"),
        };
        var text = new TextBlock
        {
            Text = Format.Bidi(step.Text),
            FontSize = 14,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = UiKit.Res("NeuroTextBrush"),
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(check);
        grid.Children.Add(text);

        if (step.Reversible || step.UndoNeedsAdmin)
        {
            var undo = new Button
            {
                Content = Strings.Get("Common_Undo"),
                Style = UiKit.Sty("NeuroRowButtonStyle"),
                IsEnabled = step.Reversible && (AppServices.IsDemo || _planId is not null),
            };
            if (step.UndoNeedsAdmin)
            {
                // التراجع عن خطوات المدير غير متاح من التطبيق في هذه المرحلة.
                ToolTipService.SetToolTip(undo, Strings.Get("Undo_AdminLater"));
            }
            else
            {
                undo.Click += OnUndoStepClick;
            }

            Grid.SetColumn(undo, 2);
            grid.Children.Add(undo);
        }
        else if (step.Succeeded)
        {
            var note = UiKit.Text(Strings.Get("Result_NotReversible"), "NeuroCaptionStyle");
            note.Foreground = UiKit.Res("NeuroMutedBrush");
            note.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(note, 2);
            grid.Children.Add(note);
        }

        return grid;
    }

    private void OnHomeClick(object sender, RoutedEventArgs e) =>
        AppServices.Window?.NavigateTo(NavTarget.Home, null);

    private void OnLogClick(object sender, RoutedEventArgs e) =>
        AppServices.Window?.NavigateTo(NavTarget.Log, null);

    // التراجع يعمل على مستوى الخطة (PlanExecutor.RollbackAsync)، فزر الخطوة وزر «الكل» يتراجعان عن الخطة نفسها.
    // المصدر التجريبي لا ينفّذ شيئاً.
    private async void OnUndoStepClick(object sender, RoutedEventArgs e) => await UndoAsync();

    private async void OnUndoAllClick(object sender, RoutedEventArgs e) => await UndoAsync();

    private async Task UndoAsync()
    {
        if (_planId is null || AppServices.Data is not IEngineActions engine)
        {
            return;
        }

        UndoAllButton.IsEnabled = false;
        await engine.UndoPlanAsync(_planId, CancellationToken.None);
        _planId = null;
        AppServices.Window?.NavigateTo(NavTarget.Log, null);
    }
}
