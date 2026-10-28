using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// ショートスタジオ（SCR-17）。プレビューの再生・シーク・トリミングバーのドラッグ・キーボード操作（Space・←→・Ctrl+Z/Y）は
/// v1.x のショート編集と同じ。差し込みのボタンは、最後に触った文字の欄のカーソル位置へ語を入れる。
/// </summary>
public partial class StudioPageView : UserControl
{
    private const string PlayGlyph = "";
    private const string PauseGlyph = "";

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private StudioPageViewModel? _opened;
    private TextBox? _lastTextBox;
    private bool _dragging;
    private bool _playing;

    public StudioPageView()
    {
        InitializeComponent();
        TrimBar.ScrubChanged += TrimBar_ScrubChanged;
        _timer.Tick += Timer_Tick;
        Loaded += (_, _) => OpenVideo();
        DataContextChanged += (_, _) => OpenVideo();
        Unloaded += (_, _) => CloseVideo();
    }

    private StudioPageViewModel? ViewModel => DataContext as StudioPageViewModel;

    // 表示した ViewModel の動画をプレビューに読み込む（同じ ViewModel なら読み直さない）
    private void OpenVideo()
    {
        if (!IsLoaded || ViewModel is not { } vm || ReferenceEquals(vm, _opened))
        {
            return;
        }

        _opened = vm;
        Player.Source = new Uri(vm.FilePath);
        Player.Play();
        Player.Pause();
        SetPlaying(false);
        Seek.Value = 0;
        _timer.Start();
        Focus();
    }

    private void CloseVideo()
    {
        _timer.Stop();
        Player.Close();
        _opened = null;
    }

    private void SetPlaying(bool playing)
    {
        _playing = playing;
        PlayIcon.Text = playing ? PauseGlyph : PlayGlyph;
        AutomationProperties.SetName(PlayBtn, playing ? "一時停止" : "再生");
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        // 再生中は「残す範囲」だけを連続再生（削除区間・トリミング外をとばす）
        if (_playing && !_dragging && Player.NaturalDuration.HasTimeSpan)
        {
            var pos = Player.Position.TotalSeconds;
            if (vm.ResolvePlaybackPosition(pos) is double target)
            {
                if (double.IsPositiveInfinity(target))
                {
                    var start = vm.ResolvePlaybackPosition(0);
                    Player.Position = TimeSpan.FromSeconds(start is double d && !double.IsInfinity(d) ? d : 0);
                    Player.Pause();
                    SetPlaying(false);
                }
                else if (target > pos + 0.05)
                {
                    Player.Position = TimeSpan.FromSeconds(target);
                }
            }
        }

        if (!_dragging && Player.NaturalDuration.HasTimeSpan)
        {
            Seek.Value = Player.Position.TotalSeconds;
        }

        TimeText.Text = Fmt(Player.Position.TotalSeconds);
    }

    private static string Fmt(double sec) => $"{(int)(sec / 60)}:{sec % 60:00.0}";

    // 開いたら残す範囲の始点のフレームを見せる（冒頭は暗転のことが多い）
    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (Player.NaturalDuration.HasTimeSpan)
        {
            Seek.Maximum = Player.NaturalDuration.TimeSpan.TotalSeconds;
            ShowFrameAt(ViewModel?.TrimStart ?? 0);
        }
    }

    private void Player_MediaEnded(object sender, RoutedEventArgs e) => SetPlaying(false);

    private void PlayPause_Click(object sender, RoutedEventArgs e)
    {
        if (_playing)
        {
            Player.Pause();
        }
        else
        {
            Player.Play();
        }

        SetPlaying(!_playing);
    }

    private void Seek_DragStarted(object sender, System.Windows.Controls.Primitives.DragStartedEventArgs e) => _dragging = true;

    private void Seek_DragCompleted(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        _dragging = false;
        Player.Position = TimeSpan.FromSeconds(Seek.Value);
    }

    private void Seek_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Math.Abs(Player.Position.TotalSeconds - e.NewValue) > 0.5)
        {
            Player.Position = TimeSpan.FromSeconds(e.NewValue);
        }
    }

    // トリミングバーのつまみをドラッグ中は、その時間のフレームを見せる
    private void TrimBar_ScrubChanged(object? sender, double seconds) => ShowFrameAt(seconds);

    private void ShowFrameAt(double seconds)
    {
        if (!Player.NaturalDuration.HasTimeSpan)
        {
            return;
        }

        if (_playing)
        {
            Player.Pause();
            SetPlaying(false);
        }

        var t = Math.Clamp(seconds, 0, Player.NaturalDuration.TimeSpan.TotalSeconds);
        Player.Position = TimeSpan.FromSeconds(t);
        Seek.Value = t;
        TimeText.Text = Fmt(t);
    }

    /// <summary>Space＝再生/停止、←/→＝コマ送り、Ctrl+Z/Y＝取り消し/やり直し（文字の入力中は効かない）。</summary>
    private void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm || Keyboard.FocusedElement is TextBox)
        {
            return;
        }

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var focused = Keyboard.FocusedElement;
        switch (e.Key)
        {
            case Key.Z when ctrl:
                if (vm.UndoCommand.CanExecute(null)) vm.UndoCommand.Execute(null);
                break;
            case Key.Y when ctrl:
                if (vm.RedoCommand.CanExecute(null)) vm.RedoCommand.Execute(null);
                break;
            case Key.Space:
                PlayPause_Click(this, new RoutedEventArgs());
                break;
            case Key.Left when focused is not Slider:
                ShowFrameAt(Player.Position.TotalSeconds - (1.0 / 30.0));
                break;
            case Key.Right when focused is not Slider:
                ShowFrameAt(Player.Position.TotalSeconds + (1.0 / 30.0));
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    // 始点/終点をフレーム単位で動かす（Tag は "start:±N" / "end:±N"）。動かした位置を見せる
    private void TrimNudge_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || sender is not Button { Tag: string tag })
        {
            return;
        }

        var parts = tag.Split(':');
        if (parts.Length == 2 && int.TryParse(parts[1], out var frames))
        {
            ShowFrameAt(vm.NudgeTrim(parts[0] == "start", frames));
        }
    }

    private void CutStart_Click(object sender, RoutedEventArgs e) => ViewModel?.MarkRemoveStart(Player.Position.TotalSeconds);

    private void CutEnd_Click(object sender, RoutedEventArgs e) => ViewModel?.MarkRemoveEndAndApply(Player.Position.TotalSeconds);

    private void ThumbFromPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
        {
            vm.ThumbnailTime = Player.Position.TotalSeconds;
        }
    }

    private void SafeArea_Toggle(object sender, RoutedEventArgs e) =>
        SafeAreaLayer.Visibility = ((CheckBox)sender).IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    // ---- 文字 ----

    // 差し込みのボタンを押したときに入れる先として、最後に触った文字の欄を覚えておく
    private void TextStep_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is TextBox { Tag: "LineText" } box)
        {
            _lastTextBox = box;
        }
    }

    private void InsertToken_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string token })
        {
            return;
        }

        var box = _lastTextBox is { IsLoaded: true } ? _lastTextBox : FirstLineBox();
        if (box is null)
        {
            return;
        }

        box.SelectedText = token;
        box.CaretIndex = box.SelectionStart + box.SelectionLength;
        box.SelectionLength = 0;
        box.Focus();
    }

    // まだどの欄にも触れていなければ、コメントの 1 行目（無ければタイトルの 1 行目）に入れる
    private TextBox? FirstLineBox()
    {
        foreach (var items in new[] { CommentItems, TitleItems })
        {
            if (items.IsVisible && items.Items.Count > 0
                && items.ItemContainerGenerator.ContainerFromIndex(0) is DependencyObject container
                && FindChild<TextBox>(container) is { } box)
            {
                return box;
            }
        }

        return null;
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm || sender is not FrameworkElement { DataContext: TextLine line })
        {
            return;
        }

        if (vm.TitleLines.Contains(line))
        {
            vm.RemoveTitleLineCommand.Execute(line);
        }
        else
        {
            vm.RemoveCommentLineCommand.Execute(line);
        }
    }

    private static T? FindChild<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found)
            {
                return found;
            }

            if (FindChild<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    // ---- キャラ名の認識 ----

    private void EditFighterMap_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        SafeAsync.Run(async () =>
        {
            var dialog = new FighterMapEditorWindow { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() == true)
            {
                await vm.RedetectTagsCommand.ExecuteAsync(null);
            }
        }, "StudioPageView.EditFighterMap_Click");
    }

    private void ShowOcrImages_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        SafeAsync.Run(async () =>
        {
            var report = await vm.BuildOcrDebugAsync();
            if (report.Images.Count == 0)
            {
                vm.ShowToast("OCR 画像を作れませんでした（OCR の言語が入っていないか、対戦カードがありません）。");
                return;
            }

            new OcrDebugWindow(report) { Owner = Window.GetWindow(this) }.Show();
        }, "StudioPageView.ShowOcrImages_Click");
    }
}
