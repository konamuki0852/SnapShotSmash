using System.Windows;
using System.Windows.Media;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// 値の推移を折れ線で描く（統計タイルの小グラフ・戦績の世界戦闘力の推移）。値の最小〜最大を高さいっぱいに広げ、
/// 最後の点を強調する。<see cref="ShowArea"/> で線の下を薄く塗る。
/// </summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(Brushes.Goldenrod, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(Sparkline), new FrameworkPropertyMetadata(2.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowAreaProperty = DependencyProperty.Register(
        nameof(ShowArea), typeof(bool), typeof(Sparkline), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush Stroke
    {
        get => (Brush)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public bool ShowArea
    {
        get => (bool)GetValue(ShowAreaProperty);
        set => SetValue(ShowAreaProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var values = Values;
        if (values is null || values.Count < 2 || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var pad = StrokeThickness + 2;
        var (min, max) = (values.Min(), values.Max());
        var range = max - min;
        Point At(int i) => new(
            pad + ((ActualWidth - (2 * pad)) * i / (values.Count - 1)),
            range <= 0 ? ActualHeight / 2 : pad + ((ActualHeight - (2 * pad)) * (1 - ((values[i] - min) / range))));

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(At(0), false, false);
            for (var i = 1; i < values.Count; i++)
            {
                ctx.LineTo(At(i), true, true);
            }
        }

        line.Freeze();
        if (ShowArea && Stroke is SolidColorBrush solid)
        {
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(At(0).X, ActualHeight), true, true);
                for (var i = 0; i < values.Count; i++)
                {
                    ctx.LineTo(At(i), true, true);
                }

                ctx.LineTo(new Point(At(values.Count - 1).X, ActualHeight), true, true);
            }

            area.Freeze();
            var fill = new SolidColorBrush(solid.Color) { Opacity = 0.12 };
            fill.Freeze();
            dc.DrawGeometry(fill, null, area);
        }

        var pen = new Pen(Stroke, StrokeThickness) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
        dc.DrawEllipse(Stroke, null, At(values.Count - 1), StrokeThickness + 1.5, StrokeThickness + 1.5);
    }
}
