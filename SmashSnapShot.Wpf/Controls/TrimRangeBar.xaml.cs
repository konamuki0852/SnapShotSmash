using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// 残す範囲を示すドラッグ式トリミングバー。
/// 始点/終点ハンドルで開始・終了時間を、中央(本体)ドラッグで範囲ごと水平移動できる。
/// 除去区間(中間カット)は灰色で重ねて表示する。
/// </summary>
public partial class TrimRangeBar : UserControl
{
    private const double MinGapSec = 0.3;
    private const double HandleWidth = 14;

    private enum DragMode { None, Left, Right, Body }
    private DragMode _mode = DragMode.None;
    private double _startX;
    private double _initStart, _initEnd;

    /// <summary>
    /// ドラッグ中の「動かしているツマミ」の時間(秒)を通知する。
    /// 始点/本体ドラッグでは残す範囲の先頭、終点ドラッグでは末尾を返す。
    /// プレビュー(本体動画)をその時間へシークするために使う。
    /// </summary>
    public event EventHandler<double>? ScrubChanged;

    public TrimRangeBar()
    {
        InitializeComponent();
        MouseMove += OnMouseMove;
        MouseLeftButtonUp += OnMouseUp;
        LostMouseCapture += (_, _) => _mode = DragMode.None;
    }

    // ===== 依存プロパティ =====
    public static readonly DependencyProperty TotalProperty = Reg(nameof(Total), 0.0);
    public static readonly DependencyProperty TrimStartProperty =
        DependencyProperty.Register(nameof(TrimStart), typeof(double), typeof(TrimRangeBar),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnLayoutChanged));
    public static readonly DependencyProperty TrimEndProperty =
        DependencyProperty.Register(nameof(TrimEnd), typeof(double), typeof(TrimRangeBar),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnLayoutChanged));
    public static readonly DependencyProperty RemovedRangesProperty =
        DependencyProperty.Register(nameof(RemovedRanges), typeof(System.Collections.IEnumerable), typeof(TrimRangeBar),
            new PropertyMetadata(null, OnRemovedRangesChanged));

    public double Total { get => (double)GetValue(TotalProperty); set => SetValue(TotalProperty, value); }
    public double TrimStart { get => (double)GetValue(TrimStartProperty); set => SetValue(TrimStartProperty, value); }
    public double TrimEnd { get => (double)GetValue(TrimEndProperty); set => SetValue(TrimEndProperty, value); }
    public System.Collections.IEnumerable? RemovedRanges
    {
        get => (System.Collections.IEnumerable?)GetValue(RemovedRangesProperty);
        set => SetValue(RemovedRangesProperty, value);
    }

    private static DependencyProperty Reg(string name, double def) =>
        DependencyProperty.Register(name, typeof(double), typeof(TrimRangeBar),
            new FrameworkPropertyMetadata(def, OnLayoutChanged));

    private static void OnLayoutChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((TrimRangeBar)d).Redraw();

    private static void OnRemovedRangesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var bar = (TrimRangeBar)d;
        if (e.OldValue is INotifyCollectionChanged oldC) oldC.CollectionChanged -= bar.OnRemovedCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged newC) newC.CollectionChanged += bar.OnRemovedCollectionChanged;
        bar.Redraw();
    }

    private void OnRemovedCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Redraw();

    private void Track_SizeChanged(object sender, SizeChangedEventArgs e) => Redraw();

    private double W => Track.ActualWidth;
    private double XOf(double t) => Total > 0 ? t / Total * W : 0;
    private double TimeOf(double x) => W > 0 ? Math.Clamp(x / W * Total, 0, Total) : 0;

    private void Redraw()
    {
        if (Track is null || W <= 0 || Total <= 0) return;
        var h = Track.ActualHeight;

        var xs = XOf(TrimStart);
        var xe = XOf(TrimEnd <= 0 ? Total : TrimEnd);

        Canvas.SetLeft(KeepRect, xs);
        KeepRect.Width = Math.Max(0, xe - xs);
        KeepRect.Height = h;

        LeftHandle.Height = h;
        RightHandle.Height = h;
        Canvas.SetLeft(LeftHandle, xs);
        Canvas.SetLeft(RightHandle, xe - HandleWidth);

        // 除去区間(灰)を残す範囲内に描画し、除去分を合計
        var winLo = TrimStart;
        var winHi = TrimEnd <= 0 ? Total : TrimEnd;
        double removedSum = 0;
        RemovedLayer.Children.Clear();
        if (RemovedRanges is not null)
        {
            foreach (var item in RemovedRanges)
            {
                var (s, en) = ReadRange(item);
                var lo = Math.Max(s, winLo);
                var hi = Math.Min(en, winHi);
                if (hi - lo <= 0) continue;
                removedSum += hi - lo;
                var rx = XOf(lo);
                var rect = new Rectangle
                {
                    Width = Math.Max(1, XOf(hi) - rx),
                    Height = h,
                    Fill = (Brush)FindResource("MutedBrush")
                };
                Canvas.SetLeft(rect, rx);
                RemovedLayer.Children.Add(rect);
            }
        }

        // 中央にトリミング後の長さを表示
        var kept = Math.Max(0, (winHi - winLo) - removedSum);
        DurText.Text = FormatDuration(kept);
    }

    private static string FormatDuration(double sec)
    {
        var m = (int)(sec / 60);
        var s = sec % 60;
        return m > 0 ? $"{m}:{s:00.0}" : $"{s:0.0}秒";
    }

    private static (double Start, double End) ReadRange(object item)
    {
        var t = item.GetType();
        var s = (double)(t.GetProperty("Start")?.GetValue(item) ?? 0.0);
        var e = (double)(t.GetProperty("End")?.GetValue(item) ?? 0.0);
        return (Math.Min(s, e), Math.Max(s, e));
    }

    // ===== ドラッグ =====
    private void Left_Down(object sender, MouseButtonEventArgs e) => Begin(DragMode.Left, e);
    private void Right_Down(object sender, MouseButtonEventArgs e) => Begin(DragMode.Right, e);
    private void Body_Down(object sender, MouseButtonEventArgs e) => Begin(DragMode.Body, e);

    private void Begin(DragMode mode, MouseButtonEventArgs e)
    {
        _mode = mode;
        _startX = e.GetPosition(Track).X;
        _initStart = TrimStart;
        _initEnd = TrimEnd <= 0 ? Total : TrimEnd;
        CaptureMouse();
        RaiseScrub();
        e.Handled = true;
    }

    /// <summary>動かしているツマミ側の時間をプレビューへ通知する</summary>
    private void RaiseScrub()
    {
        var t = _mode == DragMode.Right ? (TrimEnd <= 0 ? Total : TrimEnd) : TrimStart;
        ScrubChanged?.Invoke(this, t);
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_mode == DragMode.None || Total <= 0) return;
        var x = e.GetPosition(Track).X;

        switch (_mode)
        {
            case DragMode.Left:
                TrimStart = Math.Clamp(TimeOf(x), 0, (TrimEnd <= 0 ? Total : TrimEnd) - MinGapSec);
                break;
            case DragMode.Right:
                TrimEnd = Math.Clamp(TimeOf(x), TrimStart + MinGapSec, Total);
                break;
            case DragMode.Body:
                var dt = (x - _startX) / W * Total;
                var width = _initEnd - _initStart;
                var newStart = Math.Clamp(_initStart + dt, 0, Total - width);
                TrimStart = newStart;
                TrimEnd = newStart + width;
                break;
        }

        RaiseScrub();
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        _mode = DragMode.None;
        ReleaseMouseCapture();
    }
}
