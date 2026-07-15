using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>メインウィンドウ。<see cref="ViewModels.MainViewModel"/> をDataContextに、フェーズ切替で1画面に集約。</summary>
public partial class MainWindow : Window
{
    // ショート編集ビュー（SCR-02）が快適に収まる最小サイズ（旧・専用ウィンドウの規定値）
    private const double ShortFormMinWidth = 980;
    private const double ShortFormPreferredWidth = 1200;
    private const double ShortFormPreferredHeight = 900;
    private double _homeMinWidth;

    public MainWindow()
    {
        InitializeComponent();
        _homeMinWidth = MinWidth;
        Services.WindowPlacementService.Apply(this, "Main");
        Closing += (_, _) =>
        {
            // ショート編集中の終了でも設定保存・一時画像の清掃を行う
            ShortEditor.CloseEditor();
            Services.WindowPlacementService.Save(this, "Main");
        };
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    // ドロップ可能を示すハイライト用のテーマ由来ブラシ（薄い緑のにじみ）
    private Brush? _dropTint;

    /// <summary>
    /// ショート動画化ビュー（SCR-02）へ画面内遷移する。Home（各フェーズ）や
    /// カット動画一覧（SCR-09）の「ショート化」から呼ばれる。編集に十分な広さへウィンドウを広げる。
    /// </summary>
    public void NavigateToShortForm(string filePath)
    {
        if (!System.IO.File.Exists(filePath)) return;

        ViewModel.IsShortFormOpen = true;
        ShortEditor.Open(filePath);

        MinWidth = ShortFormMinWidth;
        if (Width < ShortFormPreferredWidth) Width = ShortFormPreferredWidth;
        if (Height < ShortFormPreferredHeight) Height = ShortFormPreferredHeight;
        Activate();
    }

    // 左上の「← 戻る」: ショート編集を終了（設定保存・清掃）して Home 画面へ戻る
    private void BackToHome_Click(object sender, RoutedEventArgs e)
    {
        ShortEditor.CloseEditor();
        ViewModel.IsShortFormOpen = false;
        ViewModel.Phase = AppPhase.SelectFile;
        MinWidth = _homeMinWidth;
    }

    private void OpenHelp_Click(object sender, RoutedEventArgs e)
        => new HelpWindow { Owner = this }.ShowDialog();

    private void OpenFileManager_Click(object sender, RoutedEventArgs e)
        => new FileManagerHubWindow { Owner = this }.Show();

    /// <summary>
    /// サムネ一覧（レビュー）のホイールスクロールを、Windowsのマウス設定
    /// 「1回でスクロールする行数」に合わせる。既定では1ノッチ＝1行ぶんしか動かないため、
    /// 設定行数ぶん（-1 のときは1ページぶん）スクロールする。
    /// </summary>
    private void Scenes_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var notches = Math.Max(1, Math.Abs(e.Delta) / 120);
        var lines = SystemParameters.WheelScrollLines; // -1 のときは1画面ずつ
        if (lines < 0)
        {
            for (int i = 0; i < notches; i++)
                if (e.Delta > 0) MainScroll.PageUp(); else MainScroll.PageDown();
        }
        else
        {
            for (int i = 0; i < lines * notches; i++)
                if (e.Delta > 0) MainScroll.LineUp(); else MainScroll.LineDown();
        }
        e.Handled = true;
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        var ok = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
        SetDropHighlight(ok); // ドラッグ中はドロップ先を明示
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => SetDropHighlight(false);

    private void Window_Drop(object sender, DragEventArgs e)
    {
        SetDropHighlight(false);
        // ショート編集中の誤ドロップでファイル選択を書き換えない
        if (ViewModel.IsShortFormOpen) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            ViewModel.SetFiles(files);
    }

    /// <summary>ドロップ先（DropZone）の枠と背景を強調/解除する。</summary>
    private void SetDropHighlight(bool on)
    {
        if (DropZone is null) return;

        if (on && _dropTint is null && TryFindResource("SuccessBrush") is SolidColorBrush success)
        {
            var tint = new SolidColorBrush(success.Color) { Opacity = 0.18 };
            tint.Freeze();
            _dropTint = tint;
        }

        DropZone.BorderBrush = on && TryFindResource("SuccessBrush") is Brush b ? b : Brushes.Transparent;
        DropZone.Background = on && _dropTint is not null
            ? _dropTint
            : (Brush)FindResource("Surface2Brush");
    }
}
