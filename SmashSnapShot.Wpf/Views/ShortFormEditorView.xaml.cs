using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Resources;
using SmashSnapShot.Wpf.Services;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// ショート動画化エディタのビュー（SCR-02。プレビュー・トリミング・装飾・書き出し）。
/// 別ウィンドウではなくメイン画面（<see cref="MainWindow"/>）の「ショート化」タブ内で使う。
/// <see cref="Open"/> で動画を読み込み、<see cref="CloseEditor"/>（別動画への切替やアプリ終了時）で
/// 設定保存と一時画像の清掃を行う。
/// </summary>
public partial class ShortFormEditorView : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _dragging;
    private bool _playing;

    public ShortFormEditorView()
    {
        InitializeComponent();

        // 親(MainWindow)の DataContext(MainViewModel) を継承させない。
        // 本ビューの DataContext は Open/CloseEditor が管理する（未編集時は null）。
        DataContext = null;

        // トリミングバーのツマミをドラッグ中、その時間の本動画フレームをプレビューに表示する
        TrimBar.ScrubChanged += TrimBar_ScrubChanged;
        _timer.Tick += Timer_Tick;
    }

    private ShortFormEditorViewModel? ViewModel => DataContext as ShortFormEditorViewModel;

    /// <summary>編集対象を読み込んで表示を開始する。既に編集中なら設定保存・清掃してから切り替える。</summary>
    public void Open(string filePath)
    {
        CloseEditor();

        DataContext = new ShortFormEditorViewModel(filePath);
        FilePathBox.Text = filePath; // 上部のファイルパス欄に反映
        ShowGsp(filePath);           // ファイル名から世界戦闘力を取り出して表示
        Player.Source = new Uri(filePath);
        Player.Play();
        Player.Pause();
        _playing = false;
        PlayBtn.Content = "▶";
        Seek.Value = 0;
        _timer.Start();
        Focus(); // キーボードショートカット（Space/←→/Ctrl+Z）を効かせる
    }

    /// <summary>編集を終了する（設定保存・一時画像の清掃・プレビュー解放）。未編集なら何もしない。</summary>
    public void CloseEditor()
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        _timer.Stop();
        Player.Close();
        // 時間トリミング以外の設定を保存（次動画/再起動で復元）
        vm.SaveSettings();
        // 対戦カード・サムネイルの一時画像を片付ける
        vm.CleanupTemp();
        DataContext = null;
    }

    /// <summary>
    /// ファイル名から世界戦闘力(GSP)を取り出し、上部にカンマ区切りで表示する（テロップ等へのコピー用）。
    /// 分割時命名 <c>{元名}_{連番}_{GSP}</c>／GSP 抽出のリネーム <c>{元名}_GSP{GSP}</c> に対応。未検出は非表示。
    /// </summary>
    private void ShowGsp(string filePath)
    {
        if (GspParsing.TryParseFromFileName(filePath, out var gsp))
        {
            GspBox.Text = GspParsing.Format(gsp);
            GspPanel.Visibility = Visibility.Visible;
        }
        else
        {
            GspBox.Text = "";
            GspPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (ViewModel is not { } vm)
        {
            return;
        }

        // 再生中は「残す範囲」だけを連続再生（削除区間・トリミング外をスキップ）
        if (_playing && !_dragging && Player.NaturalDuration.HasTimeSpan)
        {
            var pos = Player.Position.TotalSeconds;
            var resolved = vm.ResolvePlaybackPosition(pos);
            if (resolved is double target)
            {
                if (double.IsPositiveInfinity(target))
                {
                    // 末尾に到達 → 残す範囲の先頭へ戻して停止
                    var start = vm.ResolvePlaybackPosition(0);
                    var startPos = start is double d && !double.IsInfinity(d) ? d : 0;
                    Player.Position = TimeSpan.FromSeconds(startPos);
                    Player.Pause();
                    _playing = false;
                    PlayBtn.Content = "▶";
                }
                else if (target > pos + 0.05)
                {
                    Player.Position = TimeSpan.FromSeconds(target); // ギャップをスキップ
                }
            }
        }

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

    /// <summary>
    /// トリミングバーのツマミをドラッグ中、その時間の本動画フレームをプレビューに表示する。
    /// MediaElementは ScrubbingEnabled=True なので一時停止中でも Position 変更でフレームが描画される。
    /// </summary>
    private void TrimBar_ScrubChanged(object? sender, double seconds)
    {
        if (!Player.NaturalDuration.HasTimeSpan) return;
        // ドラッグ中は再生を止めて、そのフレームを見せる
        if (_playing) { Player.Pause(); PlayBtn.Content = "▶"; _playing = false; }

        var t = Math.Clamp(seconds, 0, Player.NaturalDuration.TimeSpan.TotalSeconds);
        Player.Position = TimeSpan.FromSeconds(t);
        Seek.Value = t;
        TimeText.Text = Fmt(t);
    }

    /// <summary>
    /// キーボードショートカット: Space=再生/停止、←/→=コマ送り、Ctrl+Z/Y=取消/やり直し。
    /// テキスト入力中は無効、スライダー操作中は矢印キーを優先する。
    /// </summary>
    private void View_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm) return;

        var focused = Keyboard.FocusedElement;
        if (focused is TextBox) return; // テキスト編集を優先

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.Z when ctrl:
                if (vm.UndoCommand.CanExecute(null)) vm.UndoCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Y when ctrl:
                if (vm.RedoCommand.CanExecute(null)) vm.RedoCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Space:
                PlayPause_Click(this, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.Left when focused is not Slider:
                StepFrame(-1);
                e.Handled = true;
                break;
            case Key.Right when focused is not Slider:
                StepFrame(+1);
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// 始点/終点をフレーム単位で微調整するボタン。Tag は "start:±N" / "end:±N"。
    /// 調整後、その位置へプレビューをシークして変更したフレームを表示する。
    /// </summary>
    private void TrimNudge_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        if (sender is not Button button || button.Tag is not string tag) return;
        var parts = tag.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var frames)) return;

        var pos = vm.NudgeTrim(parts[0] == "start", frames);

        if (!Player.NaturalDuration.HasTimeSpan) return;
        if (_playing) { Player.Pause(); PlayBtn.Content = "▶"; _playing = false; }
        var t = Math.Clamp(pos, 0, Player.NaturalDuration.TimeSpan.TotalSeconds);
        Player.Position = TimeSpan.FromSeconds(t);
        Seek.Value = t;
        TimeText.Text = Fmt(t);
    }

    /// <summary>1フレーム単位で前後にコマ送りする（一時停止してフレーム表示）。</summary>
    private void StepFrame(int direction)
    {
        if (!Player.NaturalDuration.HasTimeSpan) return;
        if (_playing) { Player.Pause(); PlayBtn.Content = "▶"; _playing = false; }

        var step = 1.0 / 30.0; // 約1フレーム
        var t = Math.Clamp(Player.Position.TotalSeconds + direction * step,
                           0, Player.NaturalDuration.TimeSpan.TotalSeconds);
        Player.Position = TimeSpan.FromSeconds(t);
        Seek.Value = t;
        TimeText.Text = Fmt(t);
    }

    private void OpenLayoutSettings_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        new LayoutSettingsWindow(vm) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void SafeArea_Toggle(object sender, RoutedEventArgs e)
        => SafeAreaLayer.Visibility = ((System.Windows.Controls.CheckBox)sender).IsChecked == true
            ? Visibility.Visible : Visibility.Collapsed;

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;

        var path = vm.PrepareExportPath();
        if (path is null) return; // キャンセル or 検証NG

        // 現在の編集内容をスナップショットしたジョブをキューに投入（非モーダルで並行処理）
        var job = vm.BuildRenderJob(path);
        if (job is null) return; // オーバーレイ生成失敗（トースト表示済み）

        ViewModels.ShortFormRenderQueue.Instance.Enqueue(job);
        vm.ShowToast("キューに追加しました。書き出し中も編集を続けられます。");
        ShortFormQueueWindow.ShowQueue();
    }

    private void EditAnother_Click(object sender, RoutedEventArgs e) => OpenAnotherVideo();

    // 上部の「参照...」: 編集する動画を選ぶ（未選択からの初回選択・差し替えの両方）
    private void BrowseFile_Click(object sender, RoutedEventArgs e) => OpenAnotherVideo();

    /// <summary>動画を選び、現在の設定を保存してから同じビューで編集を開き直す（未編集時は新規に開く）。</summary>
    private void OpenAnotherVideo()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "ショート動画化する動画を選択",
            Filter = UiStrings.VideoFileFilter,
            // ホームの「ショート動画化」での動画選択と同じ初期フォルダにそろえる
            InitialDirectory = AppSettings.SavedVideoInitialDir()
        };
        if (dialog.ShowDialog() != true) return; // キャンセル時は現在の編集を継続

        // Open が現在の編集を保存・清掃（CloseEditor）してから新しい動画へ切り替える
        Open(dialog.FileName);
    }

    private void ThumbFromPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } vm)
            vm.ThumbnailTime = Player.Position.TotalSeconds;
    }

    private void EditFighterMap_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        SafeAsync.Run(async () =>
        {
            var dlg = new FighterMapEditorWindow { Owner = Window.GetWindow(this) };
            if (dlg.ShowDialog() == true)
                await vm.RedetectTagsCommand.ExecuteAsync(null); // 新しいマップで再推定
        }, "ShortFormEditorView.EditFighterMap_Click");
    }

    private void ShowOcrImages_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } vm) return;
        SafeAsync.Run(async () =>
        {
            var images = await vm.BuildOcrDebugAsync();
            if (images.Count == 0)
            {
                MessageBox.Show("OCR画像を生成できませんでした（OCR言語が未導入か、対戦カードがありません）。",
                    "OCR画像の確認", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new OcrDebugWindow(images) { Owner = Window.GetWindow(this) }.Show();
        }, "ShortFormEditorView.ShowOcrImages_Click");
    }

    private void CutStart_Click(object sender, RoutedEventArgs e)
        => ViewModel?.MarkRemoveStart(Player.Position.TotalSeconds);

    private void CutEnd_Click(object sender, RoutedEventArgs e)
        => ViewModel?.MarkRemoveEndAndApply(Player.Position.TotalSeconds);
}
