using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// 取り込み結果の確認（SCR-15-I02〜I05）の録画全体の帯。区間を時刻に比例した位置・幅で 1 本に描き（試合＝勝ち緑／負け灰／
/// 判定不可は斜線、試合以外＝細い暗色帯）、選択範囲の枠と時刻の目盛りを重ねる。ドラッグで選択範囲を決め、クリックで区間を選ぶ。
/// 区間が数百あっても軽いように、要素を並べず自前で描く。
/// </summary>
public sealed class TimelineBand : FrameworkElement
{
    private const double BandHeight = 56;
    private const double TickAreaHeight = 22;
    private const double DragThreshold = 4;

    private static readonly Brush TrackBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x1E, 0x22, 0x2A)));
    private static readonly Brush LoseBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x5B, 0x61, 0x70)));
    private static readonly Brush UnjudgedBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x4A, 0x50, 0x5C)));
    private static readonly Brush NonMatchBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x3A, 0x3F, 0x4B)));
    private static readonly Brush UnknownBrush = Frozen(new LinearGradientBrush
    {
        MappingMode = BrushMappingMode.Absolute,
        SpreadMethod = GradientSpreadMethod.Repeat,
        StartPoint = new Point(0, 0),
        EndPoint = new Point(6, 6),
        GradientStops =
        {
            new GradientStop(Color.FromRgb(0x8A, 0x90, 0x9E), 0),
            new GradientStop(Color.FromRgb(0x8A, 0x90, 0x9E), 0.5),
            new GradientStop(Color.FromRgb(0x3A, 0x3F, 0x4B), 0.5),
            new GradientStop(Color.FromRgb(0x3A, 0x3F, 0x4B), 1),
        },
    });

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<ReviewSegmentViewModel>), typeof(TimelineBand),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TotalSecondsProperty = DependencyProperty.Register(
        nameof(TotalSeconds), typeof(double), typeof(TimelineBand), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ViewStartProperty = DependencyProperty.Register(
        nameof(ViewStart), typeof(double), typeof(TimelineBand), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ViewEndProperty = DependencyProperty.Register(
        nameof(ViewEnd), typeof(double), typeof(TimelineBand), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectionStartProperty = DependencyProperty.Register(
        nameof(SelectionStart), typeof(double), typeof(TimelineBand),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty SelectionEndProperty = DependencyProperty.Register(
        nameof(SelectionEnd), typeof(double), typeof(TimelineBand),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>描き直しの合図（勝敗・チェックが変わったときに増える）。</summary>
    public static readonly DependencyProperty VersionProperty = DependencyProperty.Register(
        nameof(Version), typeof(int), typeof(TimelineBand), new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>区間をクリックしたときに、その区間を引数に実行するコマンド。</summary>
    public static readonly DependencyProperty SegmentClickCommandProperty = DependencyProperty.Register(
        nameof(SegmentClickCommand), typeof(ICommand), typeof(TimelineBand));

    private Point? _pressAt;
    private bool _dragging;

    public TimelineBand()
    {
        Cursor = Cursors.Hand;
        Focusable = false;
    }

    public IReadOnlyList<ReviewSegmentViewModel>? Segments
    {
        get => (IReadOnlyList<ReviewSegmentViewModel>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public double TotalSeconds
    {
        get => (double)GetValue(TotalSecondsProperty);
        set => SetValue(TotalSecondsProperty, value);
    }

    public double ViewStart
    {
        get => (double)GetValue(ViewStartProperty);
        set => SetValue(ViewStartProperty, value);
    }

    public double ViewEnd
    {
        get => (double)GetValue(ViewEndProperty);
        set => SetValue(ViewEndProperty, value);
    }

    public double SelectionStart
    {
        get => (double)GetValue(SelectionStartProperty);
        set => SetValue(SelectionStartProperty, value);
    }

    public double SelectionEnd
    {
        get => (double)GetValue(SelectionEndProperty);
        set => SetValue(SelectionEndProperty, value);
    }

    public int Version
    {
        get => (int)GetValue(VersionProperty);
        set => SetValue(VersionProperty, value);
    }

    public ICommand? SegmentClickCommand
    {
        get => (ICommand?)GetValue(SegmentClickCommandProperty);
        set => SetValue(SegmentClickCommandProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width, BandHeight + TickAreaHeight);

    protected override void OnRender(DrawingContext dc)
    {
        var width = ActualWidth;
        if (width <= 0 || ViewEnd <= ViewStart)
        {
            return;
        }

        dc.DrawRoundedRectangle(TrackBrush, null, new Rect(0, 0, width, BandHeight), 6, 6);
        foreach (var segment in Segments ?? [])
        {
            var span = TimelineLayout.Place(segment.Segment.StartSec, segment.Segment.EndSec, ViewStart, ViewEnd);
            if (span.Width <= 0)
            {
                continue;
            }

            var x = span.Left * width;
            var w = Math.Max(span.Width * width, 1.5);
            if (w > 3)
            {
                w -= 1; // 隣の区間との境目を見せる
            }

            var rect = segment.IsMatch ? new Rect(x, 6, w, BandHeight - 12) : new Rect(x, (BandHeight / 2) - 8, w, 16);
            if (segment.IsMatch && !segment.IsSelected)
            {
                dc.PushOpacity(0.35);
                dc.DrawRectangle(FillFor(segment), null, rect);
                dc.Pop();
            }
            else
            {
                dc.DrawRectangle(FillFor(segment), null, rect);
            }
        }

        DrawSelection(dc, width);
        DrawTicks(dc, width);
    }

    private Brush FillFor(ReviewSegmentViewModel segment)
    {
        if (!segment.IsMatch)
        {
            return NonMatchBrush;
        }

        return segment.Outcome switch
        {
            MatchOutcome.Win => Resource("SuccessBrush", Brushes.SeaGreen),
            MatchOutcome.Lose => LoseBrush,
            MatchOutcome.Unknown => UnknownBrush,
            _ => UnjudgedBrush,
        };
    }

    private void DrawSelection(DrawingContext dc, double width)
    {
        var span = TimelineLayout.Place(SelectionStart, SelectionEnd, ViewStart, ViewEnd);
        if (span.Width <= 0)
        {
            return;
        }

        var accent = Resource("AccentBrush", Brushes.IndianRed);
        var fill = new SolidColorBrush(((SolidColorBrush)accent).Color) { Opacity = 0.10 };
        fill.Freeze();
        var pen = new Pen(accent, 2);
        pen.Freeze();
        dc.DrawRoundedRectangle(fill, pen, new Rect(span.Left * width + 1, 1, Math.Max(span.Width * width - 2, 2), BandHeight - 2), 6, 6);
    }

    private void DrawTicks(DrawingContext dc, double width)
    {
        var view = ViewEnd - ViewStart;
        var muted = Resource("MutedBrush", Brushes.Gray);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var typeface = new Typeface(new FontFamily("Yu Gothic UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        foreach (var tick in TimelineLayout.Ticks(ViewStart, ViewEnd, TimelineLayout.TickInterval(view)))
        {
            var text = new FormattedText(TimelineLayout.FormatTick(tick, TotalSeconds), CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, 11, muted, dpi);
            var x = Math.Clamp(((tick - ViewStart) / view * width) - (text.Width / 2), 0, Math.Max(0, width - text.Width));
            dc.DrawText(text, new Point(x, BandHeight + 5));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _pressAt = e.GetPosition(this);
        _dragging = false;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressAt is not Point start || !IsMouseCaptured)
        {
            return;
        }

        var now = e.GetPosition(this);
        if (!_dragging && Math.Abs(now.X - start.X) < DragThreshold)
        {
            return;
        }

        _dragging = true;
        var a = TimeAt(start.X);
        var b = TimeAt(now.X);
        SetCurrentValue(SelectionStartProperty, Math.Min(a, b));
        SetCurrentValue(SelectionEndProperty, Math.Max(a, b));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var clicked = !_dragging && _pressAt is not null;
        _pressAt = null;
        _dragging = false;
        ReleaseMouseCapture();
        if (!clicked)
        {
            return;
        }

        var time = TimeAt(e.GetPosition(this).X);
        var segment = Segments?.FirstOrDefault(s => s.Segment.StartSec <= time && time < s.Segment.EndSec);
        if (segment is not null && SegmentClickCommand?.CanExecute(segment) == true)
        {
            SegmentClickCommand.Execute(segment);
        }
    }

    private double TimeAt(double x) =>
        ActualWidth <= 0 ? ViewStart : ViewStart + (Math.Clamp(x / ActualWidth, 0, 1) * (ViewEnd - ViewStart));

    private Brush Resource(string key, Brush fallback) => TryFindResource(key) as SolidColorBrush ?? fallback;

    private static T Frozen<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
