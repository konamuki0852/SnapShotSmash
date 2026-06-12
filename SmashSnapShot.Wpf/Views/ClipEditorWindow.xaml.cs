using System.Windows;
using System.Windows.Threading;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

public partial class ClipEditorWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _dragging;
    private bool _playing;

    public ClipEditorWindow(string filePath)
    {
        InitializeComponent();
        DataContext = new ClipEditorViewModel(filePath);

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
