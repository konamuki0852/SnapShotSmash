using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// 試合のプレビュー（SCR-15 操作 3 の小窓）。元の録画を試合の範囲だけ再生する（カットはしない）。
/// </summary>
public partial class MatchPreviewWindow : Window
{
    private readonly TimeSpan _start;
    private readonly TimeSpan _end;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _playing;

    public MatchPreviewWindow(string path, double startSec, double endSec, string title)
    {
        InitializeComponent();
        Title = title;
        _start = TimeSpan.FromSeconds(startSec);
        _end = TimeSpan.FromSeconds(endSec);
        _timer.Tick += (_, _) => OnTick();
        Loaded += (_, _) =>
        {
            Player.Source = new Uri(path);
            Player.Play();
            _playing = true;
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            Player.Close();
        };
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e) => Player.Position = _start;

    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        _timer.Stop();
        ErrorText.Text = $"この録画はここでは再生できません（{e.ErrorException?.Message}）。";
        ErrorText.Visibility = Visibility.Visible;
    }

    // 試合の終わりで止め、経過を出す
    private void OnTick()
    {
        var position = Player.Position;
        if (_playing && position >= _end)
        {
            Player.Pause();
            _playing = false;
        }

        var elapsed = position - _start;
        TimeText.Text = $"{Format(elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed)} / {Format(_end - _start)}";
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space:
                if (_playing)
                {
                    Player.Pause();
                }
                else
                {
                    if (Player.Position >= _end)
                    {
                        Player.Position = _start;
                    }

                    Player.Play();
                }

                _playing = !_playing;
                break;
            case Key.Left:
                Player.Position = Max(_start, Player.Position - TimeSpan.FromSeconds(5));
                break;
            case Key.Right:
                Player.Position = Min(_end, Player.Position + TimeSpan.FromSeconds(5));
                break;
            case Key.Escape:
                Close();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;

    private static string Format(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}
