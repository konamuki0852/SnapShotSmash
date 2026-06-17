using System.Windows;
using System.Windows.Threading;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>X共有用クリップの範囲指定・無劣化カット編集ウィンドウ（動画ごとに開く）。</summary>
public partial class ClipEditorWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _dragging;
    private bool _playing;

    public ClipEditorWindow(string filePath)
    {
        InitializeComponent();
        var vm = new ClipEditorViewModel(filePath);
        DataContext = vm;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ClipEditorViewModel.StartSec)
                or nameof(ClipEditorViewModel.EndSec)
                or nameof(ClipEditorViewModel.IsOverLimit))
                UpdateRangeVisual();
        };

        Player.Source = new Uri(filePath);
        // 先頭フレームを表示するため一瞬再生して止める
        Player.Play();
        Player.Pause();

        _timer.Tick += Timer_Tick;
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Player.Close();
        };
    }

    private ClipEditorViewModel ViewModel => (ClipEditorViewModel)DataContext;

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (!_dragging && Player.NaturalDuration.HasTimeSpan)
            Seek.Value = Player.Position.TotalSeconds;
        TimeText.Text = Fmt(Player.Position.TotalSeconds);
    }

    private static string Fmt(double sec) => $"{(int)(sec / 60)}:{sec % 60:00.0}";

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan)
            Seek.Maximum = Player.NaturalDuration.TimeSpan.TotalSeconds;
        UpdateRangeVisual();
    }

    private void RangeTrack_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRangeVisual();

    /// <summary>カットして残る範囲をシークバー下のレンジバーに描画する</summary>
    private void UpdateRangeVisual()
    {
        var vm = ViewModel;
        var duration = Seek.Maximum;
        var trackWidth = RangeTrack.ActualWidth;
        if (duration <= 0 || trackWidth <= 0)
        {
            RangeFill.Width = 0;
            return;
        }

        var left = trackWidth * Math.Min(vm.StartSec, duration) / duration;

        if (vm.EndSec is null || vm.EndSec.Value <= vm.StartSec)
        {
            // 開始点のみ指定済み: 位置を細いマーカーで示す
            RangeFill.Margin = new Thickness(left, 0, 0, 0);
            RangeFill.Width = 3;
            RangeFill.Background = (System.Windows.Media.Brush)FindResource("MutedBrush");
            return;
        }

        var right = trackWidth * Math.Min(vm.EndSec.Value, duration) / duration;
        RangeFill.Margin = new Thickness(left, 0, 0, 0);
        RangeFill.Width = Math.Max(3, right - left);
        RangeFill.Background = (System.Windows.Media.Brush)FindResource(vm.IsOverLimit ? "WarnBrush" : "AccentBrush");
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        _playing = false;
        PlayPauseBtn.Content = "▶ 再生";
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_playing)
        {
            Player.Pause();
            PlayPauseBtn.Content = "▶ 再生";
        }
        else
        {
            Player.Play();
            PlayPauseBtn.Content = "⏸ 停止";
        }
        _playing = !_playing;
    }

    private void Seek_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e)
        => _dragging = true;

    private void Seek_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _dragging = false;
        Player.Position = TimeSpan.FromSeconds(Seek.Value);
    }

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // ドラッグ中のスクラブ表示と、トラック直接クリックによるシーク
        if (Math.Abs(Player.Position.TotalSeconds - e.NewValue) > 0.5)
            Player.Position = TimeSpan.FromSeconds(e.NewValue);
    }

    private void SetStart_Click(object sender, RoutedEventArgs e)
        => ViewModel.SetStart(Player.Position.TotalSeconds);

    private void SetEnd_Click(object sender, RoutedEventArgs e)
        => ViewModel.SetEnd(Player.Position.TotalSeconds);
}
