using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NeuroFix.Presentation;
using Windows.Foundation;

namespace NeuroFix.Shell.Pages;

/// <summary>مصنع عناصر الواجهة المشتركة بين الشاشات (شارات، بطاقات، حلقة الصحة).</summary>
internal static class UiKit
{
    public static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    public static Style Sty(string key) => (Style)Application.Current.Resources[key];

    /// <summary>نص من resw فيه {0} و{1}... بأرقام لاتينية.</summary>
    public static string Fmt(string key, params object[] args) =>
        Format.Bidi(string.Format(CultureInfo.InvariantCulture, Strings.Get(key), args));

    public static Brush ToneBrush(Tone tone) => tone switch
    {
        Tone.Good => Res("NeuroGreenBrush"),
        Tone.Warning => Res("NeuroAmberBrush"),
        Tone.Danger => Res("NeuroRedBrush"),
        _ => Res("NeuroSoftBrush"),
    };

    /// <summary>لون النص (الأحمر النصي أفتح من أحمر الأشرطة كما في التصميم).</summary>
    public static Brush ToneTextBrush(Tone tone) => tone switch
    {
        Tone.Danger => Res("NeuroRedTextBrush"),
        _ => ToneBrush(tone),
    };

    public static Tone ToneOf(LevelTone level) => level switch
    {
        LevelTone.Safe => Tone.Good,
        LevelTone.Medium => Tone.Warning,
        _ => Tone.Danger,
    };

    public static string LevelKey(LevelTone level) => level switch
    {
        LevelTone.Safe => "Level_Safe",
        LevelTone.Medium => "Level_Medium",
        _ => "Level_Sensitive",
    };

    public static TextBlock Text(string text, string styleKey) =>
        new() { Text = Format.Bidi(text), Style = Sty(styleKey) };

    /// <summary>شارة ملونة (حبة) بحسب النبرة.</summary>
    public static Border Pill(string text, Tone tone, double fontSize = 12, bool neutralPurple = false)
    {
        Brush bg;
        Brush fg;
        if (neutralPurple)
        {
            bg = Res("NeuroPurpleBgBrush");
            fg = Res("NeuroPurpleBrush");
        }
        else
        {
            (bg, fg) = tone switch
            {
                Tone.Good => (Res("NeuroGreenBgBrush"), Res("NeuroGreenBrush")),
                Tone.Warning => (Res("NeuroAmberBgBrush"), Res("NeuroAmberBrush")),
                Tone.Danger => (Res("NeuroRedBgBrush"), Res("NeuroRedTextBrush")),
                _ => (Res("NeuroNeutralBgBrush"), Res("NeuroTextBrush")),
            };
        }

        return new Border
        {
            Background = bg,
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(10, 2, 10, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = Format.Bidi(text),
                FontSize = fontSize,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = fg,
            },
        };
    }

    public static Border LevelPill(LevelTone level, double fontSize = 12) =>
        Pill(Strings.Get(LevelKey(level)), ToneOf(level), fontSize);

    /// <summary>شريط تقدم رفيع بلون النبرة.</summary>
    public static ProgressBar Bar(double fraction, Tone tone) => new()
    {
        Minimum = 0,
        Maximum = 100,
        Value = Math.Clamp(fraction, 0, 1) * 100,
        Height = 6,
        MinHeight = 6,
        CornerRadius = new CornerRadius(3),
        Foreground = ToneBrush(tone),
        Background = Res("NeuroBorderBrush"),
    };

    /// <summary>سطر في قائمة: يرسم خطاً سفلياً فاصلاً إلا للأخير.</summary>
    public static Border Row(UIElement child, bool last) => new()
    {
        BorderBrush = Res("NeuroBorderBrush"),
        BorderThickness = new Thickness(0, 0, 0, last ? 0 : 1),
        Padding = new Thickness(0, 12, 0, 12),
        Child = child,
    };

    /// <summary>يرسم قوس مؤشر الصحة (دائرة نصف قطرها 64 في لوحة 150×150، تبدأ من الأعلى باتجاه عقارب الساعة).</summary>
    public static void SetRingArc(Microsoft.UI.Xaml.Shapes.Path path, int score, Tone tone)
    {
        path.Stroke = ToneBrush(tone);
        var fraction = Math.Clamp(score, 0, 100) / 100d;
        if (fraction <= 0)
        {
            path.Data = null;
            return;
        }

        // دائرة كاملة لا تُرسم بقوس واحد (نقطة النهاية = البداية)، لذلك نتوقف قبلها بقليل.
        var angle = Math.Min(fraction, 0.9999) * 2d * Math.PI;
        var end = new Point(75 + (64 * Math.Sin(angle)), 75 - (64 * Math.Cos(angle)));
        var figure = new PathFigure { StartPoint = new Point(75, 11), IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(64, 64),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = angle > Math.PI,
        });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        path.Data = geometry;
    }

    /// <summary>بطاقة السبب المرجح (الثقة، التأثير، الإجراء المقترح). تُستخدم في الرئيسية والأداء.</summary>
    public static StackPanel CauseDetails(CauseModel cause, bool withColon)
    {
        var sep = withColon ? ": " : " ";
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 20 };
        line.Children.Add(LabelValue(Strings.Get("Cause_Confidence") + sep, Format.Percent(cause.Confidence), Res("NeuroTextBrush")));
        line.Children.Add(LabelValue(Strings.Get("Cause_Impact") + sep, Strings.Get(cause.ImpactKey), ToneTextBrush(cause.ImpactTone)));
        if (withColon)
        {
            line.Children.Add(LabelValue(Strings.Get("Cause_Level") + sep, Strings.Get(LevelKey(cause.Level)), ToneTextBrush(ToneOf(cause.Level))));
        }

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(line);
        return panel;
    }

    private static TextBlock LabelValue(string label, string value, Brush valueBrush)
    {
        var tb = new TextBlock { FontSize = 14, Foreground = Res("NeuroTextBrush") };
        tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run { Text = Format.Bidi(label) });
        tb.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run
        {
            Text = Format.Bidi(value),
            FontWeight = Microsoft.UI.Text.FontWeights.Bold,
            Foreground = valueBrush,
        });
        return tb;
    }
}
