using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

public partial class ShortFormEditorWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _dragging;
    private bool _playing;

    public ShortFormEditorWindow(string filePath)
    {
        InitializeComponent();
        DataContext = new ShortFormEditorViewModel(filePath);

        Player.Source = new Uri(filePath);
        Player.Play();
        Player.Pause();

        // 削除区間が増減したらシークバー表示を更新
        ViewModel.RemoveRanges.CollectionChanged += (_, _) => RedrawTrim();

        _timer.Tick += Timer_Tick;
        _timer.Start();
        Closed += (_, _) =>
        {
            _timer.Stop();
            Player.Close();
            // 対戦カードの一時PNGを片付ける
            try { if (ViewModel.MatchupCardPath is { } p && System.IO.File.Exists(p)) System.IO.File.Delete(p); }
            catch { }
        };
    }

    private ShortFormEditorViewModel ViewModel => (ShortFormEditorViewModel)DataContext;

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
        RedrawTrim();
    }

    private void TrimTrack_SizeChanged(object sender, SizeChangedEventArgs e) => RedrawTrim();

    /// <summary>削除区間をシークバー上に灰色ブロックで描画する（背景の緑＝残す区間）</summary>
    private void RedrawTrim()
    {
        if (TrimCanvas is null) return;
        TrimCanvas.Children.Clear();

        var total = ViewModel.TotalDuration;
        var w = TrimTrack.ActualWidth;
        var h = TrimTrack.ActualHeight;
        if (total <= 0 || w <= 0) return;

        var gray = (System.Windows.Media.Brush)FindResource("MutedBrush");
        foreach (var r in ViewModel.RemoveRanges)
        {
            var x = r.Start / total * w;
            var rw = Math.Max(1, (r.End - r.Start) / total * w);
            var rect = new System.Windows.Shapes.Rectangle { Width = rw, Height = h, Fill = gray };
            Canvas.SetLeft(rect, x);
            TrimCanvas.Children.Add(rect);
        }
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        _playing = false;
        PlayBtn.Content = "▶";
    }

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_playing) { Player.Pause(); PlayBtn.Content = "▶"; }
        else { Player.Play(); PlayBtn.Content = "⏸"; }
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
        if (Math.Abs(Player.Position.TotalSeconds - e.NewValue) > 0.5)
            Player.Position = TimeSpan.FromSeconds(e.NewValue);
    }

    private void SafeArea_Toggle(object sender, RoutedEventArgs e)
        => SafeAreaLayer.Visibility = ((System.Windows.Controls.CheckBox)sender).IsChecked == true
            ? Visibility.Visible : Visibility.Collapsed;

    private void CutStart_Click(object sender, RoutedEventArgs e)
        => ViewModel.MarkRemoveStart(Player.Position.TotalSeconds);

    private void CutEnd_Click(object sender, RoutedEventArgs e)
        => ViewModel.MarkRemoveEndAndApply(Player.Position.TotalSeconds);
}
