using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// メインウィンドウ。<see cref="ViewModels.MainViewModel"/> をDataContextに、
/// 「動画分割」「ショート化」「ファイル管理」の3タブで1画面に集約する。
/// </summary>
public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        // ファイル管理タブ内の2つの一覧の種別を確定（初回表示時に遅延読込）
        CutManager.Kind = ManagedFileKinds.Cut;
        ShortManager.Kind = ManagedFileKinds.Short;

        Services.WindowPlacementService.Apply(this, "Main");
        Closing += (_, _) =>
        {
            // ショート編集中の終了でも設定保存・一時画像の清掃を行う
            ShortEditor.CloseEditor();
            // 実行中の GSP 抽出があれば中断
            CutManager.CancelGsp();
            ShortManager.CancelGsp();
            Services.WindowPlacementService.Save(this, "Main");
        };
    }

    private MainViewModel ViewModel => (MainViewModel)DataContext;

    // ドロップ可能を示すハイライト用のテーマ由来ブラシ（薄い緑のにじみ）
    private Brush? _dropTint;

    /// <summary>
    /// ショート動画化ビュー（SCR-02）へ遷移する。「ショート化」タブに切り替え、
    /// 指定した動画を読み込んで編集エディタに反映する。
    /// 完了画面やカット動画一覧（SCR-09）の「ショート化」から呼ばれる。
    /// </summary>
    public void NavigateToShortForm(string filePath)
    {
        if (!System.IO.File.Exists(filePath))
        {
            return;
        }

        ViewModel.SelectedTabIndex = 1;   // ショート化タブへ
        ShortEditor.Open(filePath);       // 上部のファイルパス欄＋プレビューに反映
        Activate();
    }

    private void OpenHelp_Click(object sender, RoutedEventArgs e)
        => new HelpWindow { Owner = this }.ShowDialog();

    // レビュー画面の「タイムライン表示」: 検出シーンを時系列タイムラインで見る新画面（SCR-12）を開く。
    // 選択状態は SceneViewModel を共有するため、タイムライン側の選択もレビュー画面へ反映される。
    private void OpenSceneTimeline_Click(object sender, RoutedEventArgs e)
        => new SceneTimelineWindow(ViewModel.Scenes) { Owner = this }.ShowDialog();

    // タブ切替：ファイル管理タブに入ったら、現在の種別の一覧を遅延読込する。
    // ・ロード完了前（初期化中の空振り発火）は無視する（IsLoaded ガード）。
    // ・SelectionChanged は子（一覧やコンボ）からもバブルするため、TabControl 自身が発生源のときだけ処理する。
    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || e.Source is not TabControl || Tabs.SelectedIndex != 2)
        {
            return;
        }

        Services.SafeAsync.Run(LoadActiveFileManagerAsync, "MainWindow.Tabs_SelectionChanged");
    }

    // ファイル管理タブ内の種別セグメント切替：一覧を出し分けて遅延読込する。
    // ロード完了前は、後方定義の CutManager/ShortManager がまだ生成されておらず null 参照になるため無視する
    // （初期表示は XAML の既定＝カット表示/ショート非表示 で正しい）。
    private void FmKind_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        Services.SafeAsync.Run(async () =>
        {
            var showShort = FmKindSelector.SelectedIndex == 1;
            CutManager.Visibility = showShort ? Visibility.Collapsed : Visibility.Visible;
            ShortManager.Visibility = showShort ? Visibility.Visible : Visibility.Collapsed;
            await LoadActiveFileManagerAsync();
        }, "MainWindow.FmKind_SelectionChanged");
    }

    // 現在表示中の一覧（カット/ショート）を初回だけ読み込む。
    private Task LoadActiveFileManagerAsync()
        => FmKindSelector.SelectedIndex == 1 ? ShortManager.EnsureLoadedAsync() : CutManager.EnsureLoadedAsync();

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
        // 動画分割タブでのみドロップ先（DropZone）を強調する
        SetDropHighlight(ok && ViewModel.SelectedTabIndex == 0);
        e.Handled = true;
    }

    private void Window_DragLeave(object sender, DragEventArgs e) => SetDropHighlight(false);

    private void Window_Drop(object sender, DragEventArgs e)
    {
        SetDropHighlight(false);
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        switch (ViewModel.SelectedTabIndex)
        {
            case 0: // 動画分割: 入力ファイルとして受け取る
                ViewModel.SetFiles(files);
                break;
            case 1: // ショート化: 先頭の動画を編集対象として読み込む
                NavigateToShortForm(files[0]);
                break;
        }
    }

    /// <summary>ドロップ先（DropZone）の枠と背景を強調/解除する。</summary>
    private void SetDropHighlight(bool on)
    {
        if (DropZone is null)
        {
            return;
        }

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
