using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using NeuroFix.Presentation;

namespace NeuroFix.Shell.Pages;

/// <summary>حوار الموافقة على خطة الإصلاح: الخطوات ومستوى كل منها قبل أي تنفيذ.</summary>
public sealed partial class FixPlanDialog : ContentDialog
{
    public FixPlanDialog(PlanModel plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        InitializeComponent();

        FlowDirection = Strings.Direction;
        Title = plan.Title;
        PrimaryButtonText = Strings.Get("Plan_Approve");
        SecondaryButtonText = Strings.Get("Plan_DryRun");
        CloseButtonText = Strings.Get("Common_Cancel");

        SubtitleText.Text = Format.Bidi(plan.Subtitle);
        LevelHost.Content = UiKit.Pill(
            Strings.Get("Plan_Level") + Strings.Get(UiKit.LevelKey(plan.Level)),
            UiKit.ToneOf(plan.Level),
            13);

        foreach (var step in plan.Steps)
        {
            StepsPanel.Children.Add(BuildStep(step));
        }

        BeforeTitle.Text = Strings.Get("Plan_Before");
        BeforeText.Text = Strings.Get("Plan_BeforeText");
        AfterTitle.Text = Strings.Get("Plan_After");
        AfterText.Text = Strings.Get("Plan_AfterText");

        var adminStep = plan.Steps.FirstOrDefault(s => s.RequiresAdmin);
        if (plan.NeedsUac && adminStep is not null)
        {
            UacText.Text = UiKit.Fmt("Plan_UacNote", adminStep.Index);
        }
        else
        {
            UacNote.Visibility = Visibility.Collapsed;
        }
    }

    private static Border BuildStep(PlanStepModel step)
    {
        var number = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(14),
            Background = UiKit.Res("NeuroSelectedBrush"),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = step.Index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                Foreground = UiKit.Res("NeuroLinkBrush"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var head = new Grid { ColumnSpacing = 8 };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new TextBlock
        {
            Text = Format.Bidi(step.Title),
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = UiKit.Res("NeuroTextBrush"),
        });
        var levelPill = UiKit.LevelPill(step.Level);
        Grid.SetColumn(levelPill, 1);
        head.Children.Add(levelPill);
        if (step.RequiresAdmin)
        {
            var admin = UiKit.Pill(Strings.Get("Plan_NeedsAdmin"), Tone.Neutral);
            Grid.SetColumn(admin, 2);
            head.Children.Add(admin);
        }

        var details = new StackPanel { Spacing = 4 };
        details.Children.Add(head);
        details.Children.Add(UiKit.Text(step.Detail, "NeuroCaptionStyle"));

        var grid = new Grid { ColumnSpacing = 14 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(details, 1);
        grid.Children.Add(number);
        grid.Children.Add(details);

        return new Border
        {
            Background = UiKit.Res("NeuroInsetBrush"),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16, 14, 16, 14),
            Child = grid,
        };
    }
}
