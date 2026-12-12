using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

public sealed partial class LogPage : Page
{
    private static readonly (string Key, string ResKey)[] Filters =
    [
        ("all", "Filter_All"),
        ("ok", "Filter_Ok"),
        ("rolled_back", "Filter_RolledBack"),
        ("rejected", "Filter_Rejected"),
    ];

    private string _filter = "all";

    public LogPage()
    {
        InitializeComponent();

        TitleText.Text = Strings.Get("Nav_Log");
        SubtitleText.Text = Format.Bidi(Strings.Get("Log_Subtitle") + AppServices.DemoSuffix);
        BuildChips();

        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        await LoadAsync();
    }

    private void BuildChips()
    {
        ChipsPanel.Children.Clear();
        foreach (var (key, resKey) in Filters)
        {
            var selected = key == _filter;
            var chip = new Button
            {
                Content = Strings.Get(resKey),
                Tag = key,
                MinHeight = 44,
                Padding = new Thickness(18, 0, 18, 0),
                CornerRadius = new CornerRadius(22),
                Background = selected ? UiKit.Res("NeuroSelectedBrush") : new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Foreground = selected ? UiKit.Res("NeuroTextBrush") : UiKit.Res("NeuroSoftBrush"),
                BorderBrush = UiKit.Res("NeuroOutlineBrush"),
                BorderThickness = new Thickness(selected ? 0 : 1),
                FontWeight = selected ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal,
            };
            chip.Click += OnChipClick;
            ChipsPanel.Children.Add(chip);
        }
    }

    private async void OnChipClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key })
        {
            _filter = key;
            BuildChips();
            await LoadAsync();
        }
    }

    private async Task LoadAsync()
    {
        var rows = await AppServices.Data.GetLogAsync(_filter, CancellationToken.None);
        var now = DateTimeOffset.Now;

        TableGrid.Children.Clear();
        TableGrid.RowDefinitions.Clear();
        TableGrid.ColumnDefinitions.Clear();
        double[] widths = [120, 0, 0, 180, 96];
        for (var c = 0; c < widths.Length; c++)
        {
            TableGrid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = widths[c] > 0 ? new GridLength(widths[c]) : new GridLength(1, GridUnitType.Star),
            });
        }

        // رأس الجدول
        TableGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string[] heads = ["Log_ColTime", "Log_ColAction", "Log_ColWhy", "Log_ColResult"];
        for (var c = 0; c < heads.Length; c++)
        {
            AddCell(0, c, new TextBlock
            {
                Text = Strings.Get(heads[c]),
                FontSize = 14,
                Foreground = UiKit.Res("NeuroMutedBrush"),
            }, last: false);
        }

        AddCell(0, 4, new Border(), last: false);

        for (var r = 0; r < rows.Count; r++)
        {
            var row = rows[r];
            var last = r == rows.Count - 1;
            var line = r + 1;
            TableGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddCell(line, 0, new TextBlock
            {
                Text = Format.DayTime(row.At, now),
                FontSize = 14,
                Foreground = UiKit.Res("NeuroMutedBrush"),
            }, last);
            AddCell(line, 1, new TextBlock
            {
                Text = Format.Bidi(row.Action),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiKit.Res("NeuroTextBrush"),
            }, last);
            AddCell(line, 2, new TextBlock
            {
                Text = Format.Bidi(row.Reason),
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                Foreground = UiKit.Res("NeuroSoftBrush"),
            }, last);

            // «تراجعنا عنه تلقائياً» بلون بنفسجي مميز كما في التصميم.
            var purple = row.OutcomeKey == "Outcome_RolledBack";
            var pill = UiKit.Pill(Strings.Get(row.OutcomeKey), row.OutcomeTone, 12, purple);
            pill.HorizontalAlignment = HorizontalAlignment.Left;
            AddCell(line, 3, pill, last);

            UIElement undo = new Border();
            if (row.CanUndo || row.UndoNeedsAdmin)
            {
                var button = new Button
                {
                    Content = Strings.Get("Common_Undo"),
                    Style = UiKit.Sty("NeuroRowButtonStyle"),
                    Tag = row.PlanId,
                    IsEnabled = row.CanUndo,
                };
                if (row.UndoNeedsAdmin)
                {
                    // التراجع عن خطوات المدير غير متاح من التطبيق في هذه المرحلة.
                    ToolTipService.SetToolTip(button, Strings.Get("Undo_AdminLater"));
                }
                else
                {
                    button.Click += OnUndoClick;
                }

                undo = button;
            }

            AddCell(line, 4, undo, last);
        }
    }

    private async void OnUndoClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string planId } button && AppServices.Data is IEngineActions engine)
        {
            button.IsEnabled = false;
            await engine.UndoPlanAsync(planId, CancellationToken.None);
            await LoadAsync();
        }
    }

    private void AddCell(int row, int column, UIElement content, bool last)
    {
        var cell = new Border
        {
            Padding = new Thickness(14, 10, 14, 10),
            BorderBrush = UiKit.Res("NeuroBorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1),
            Child = content is Border { Child: null } ? null : content,
        };
        if (content is FrameworkElement fe)
        {
            fe.VerticalAlignment = VerticalAlignment.Center;
        }

        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, column);
        TableGrid.Children.Add(cell);
    }
}
