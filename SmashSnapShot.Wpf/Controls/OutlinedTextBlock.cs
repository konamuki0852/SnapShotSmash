using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// 縁取り付きテキスト。WPFのTextBlockは縁取りを持たないため、
/// FormattedTextからGeometryを生成してstroke+fillで描画する。
/// プレビューと書き出しPNGの両方で同じ見た目になる。
/// </summary>
public class OutlinedTextBlock : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = Reg<string>(nameof(Text), "");
    public static readonly DependencyProperty FillProperty = Reg<Brush>(nameof(Fill), Brushes.White);
    public static readonly DependencyProperty StrokeProperty = Reg<Brush>(nameof(Stroke), Brushes.Black);
    public static readonly DependencyProperty StrokeThicknessProperty = Reg<double>(nameof(StrokeThickness), 0);
    public static readonly DependencyProperty Stroke2Property = Reg<Brush>(nameof(Stroke2), Brushes.Black);
    public static readonly DependencyProperty Stroke2ThicknessProperty = Reg<double>(nameof(Stroke2Thickness), 0);
    public static readonly DependencyProperty FontFamilyProperty = Reg<FontFamily>(nameof(FontFamily), new FontFamily("Yu Gothic UI"));
    public static readonly DependencyProperty FontSizeProperty = Reg<double>(nameof(FontSize), 48);
    public static readonly DependencyProperty FontWeightProperty = Reg<FontWeight>(nameof(FontWeight), FontWeights.Bold);
    public static readonly DependencyProperty TextAlignmentProperty = Reg<TextAlignment>(nameof(TextAlignment), TextAlignment.Center);

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public Brush Stroke2 { get => (Brush)GetValue(Stroke2Property); set => SetValue(Stroke2Property, value); }
    public double Stroke2Thickness { get => (double)GetValue(Stroke2ThicknessProperty); set => SetValue(Stroke2ThicknessProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }
    public TextAlignment TextAlignment { get => (TextAlignment)GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }

    private static DependencyProperty Reg<T>(string name, T def) =>
        DependencyProperty.Register(name, typeof(T), typeof(OutlinedTextBlock),
            new FrameworkPropertyMetadata(def,
                FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.AffectsMeasure));

    private FormattedText? BuildText(double maxWidth)
    {
        if (string.IsNullOrEmpty(Text)) return null;
        var ft = new FormattedText(
            Text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal),
            FontSize,
            Fill ?? Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        ft.TextAlignment = TextAlignment;
        if (maxWidth > 0 && !double.IsInfinity(maxWidth))
            ft.MaxTextWidth = maxWidth;
        return ft;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var ft = BuildText(availableSize.Width);
        if (ft is null) return new Size(0, 0);
        var w = double.IsInfinity(availableSize.Width) ? ft.WidthIncludingTrailingWhitespace : availableSize.Width;
        return new Size(w, ft.Height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ft = BuildText(ActualWidth);
        if (ft is null) return;

        var geo = ft.BuildGeometry(new Point(0, 0));

        // 外側(2重目)→内側(1重目)→塗り の順で重ね、二重の縁取りを表現する。
        // ジオメトリのストロークは中心線基準のため、太さ=見た目の幅×2 で外側へ広げる。
        if (Stroke2Thickness > 0 && Stroke2 is not null)
        {
            var outer = new Pen(Stroke2, (StrokeThickness + Stroke2Thickness) * 2) { LineJoin = PenLineJoin.Round };
            outer.Freeze();
            dc.DrawGeometry(null, outer, geo);
        }
        if (StrokeThickness > 0 && Stroke is not null)
        {
            var inner = new Pen(Stroke, StrokeThickness * 2) { LineJoin = PenLineJoin.Round };
            inner.Freeze();
            dc.DrawGeometry(null, inner, geo);
        }
        dc.DrawGeometry(Fill, null, geo);
    }
}
