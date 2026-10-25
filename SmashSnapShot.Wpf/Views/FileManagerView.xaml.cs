using System.Windows.Controls;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// 作成動画の一覧（種別ごと）。ファイル管理タブ（SCR-08）に埋め込み、
/// カット動画（SCR-09）／ショート化動画（SCR-10）をセグメント切替で兼ねる。
/// 旧・専用ウィンドウ（FileManagerWindow）を UserControl 化したもの。
/// 種別は <see cref="Kind"/> に設定し、初回表示時に <see cref="EnsureLoadedAsync"/> で読み込む。
/// </summary>
public partial class FileManagerView : UserControl
{
    private FileManagerViewModel? _vm;
    private bool _loaded;

    /// <summary>表示する種別（<see cref="ManagedFileKinds.Cut"/> / <see cref="ManagedFileKinds.Short"/>）。初回読込前に設定する。</summary>
    public string Kind { get; set; } = ManagedFileKinds.Cut;

    public FileManagerView()
    {
        InitializeComponent();
    }

    /// <summary>初回表示時に VM を生成し、種別に応じて列を出し分けて一覧を読み込む（2 回目以降は何もしない）。</summary>
    public async Task EnsureLoadedAsync()
    {
        if (_loaded)
        {
            return;
        }

        _loaded = true;
        _vm = new FileManagerViewModel(Kind);
        DataContext = _vm;

        // 種別で列を出し分け：ショートは「アップロード済み／YouTube」、カットは「ショート化済み／ショート化／GSP／勝敗」
        if (Kind == ManagedFileKinds.Short)
        {
            Grid.Columns.Remove(ShortedColumn);
            Grid.Columns.Remove(MakeShortColumn);
            Grid.Columns.Remove(GspColumn);
            Grid.Columns.Remove(WinLoseColumn);
            Toolbar.Children.Remove(GspButton);
            Toolbar.Children.Remove(GspStatusText);
            Toolbar.Children.Remove(WinLoseButton);
            Toolbar.Children.Remove(WinLoseStatusText);
        }
        else
        {
            Grid.Columns.Remove(UploadedColumn);
            Grid.Columns.Remove(YouTubeColumn);
        }

        await _vm.LoadAsync();
    }

    /// <summary>表示中に一覧を再読込する（既に読み込まれている場合のみ）。</summary>
    public Task RefreshAsync() => _vm?.LoadAsync() ?? Task.CompletedTask;

    /// <summary>実行中の GSP 抽出を中断する（タブ/ウィンドウのクローズ時）。</summary>
    public void CancelGsp() => _vm?.CancelGsp();

    // 列ヘッダのクリックでその列の昇順/降順ソート（サムネ列は対象外）。
    private void ColumnHeader_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (_vm is null || sender is not GridViewColumnHeader header || header.Content is not string title)
        {
            return;
        }

        ManagedFileColumn? column = title switch
        {
            "ファイル名" => ManagedFileColumn.Name,
            "更新日" => ManagedFileColumn.Modified,
            "動画時間" => ManagedFileColumn.Duration,
            "サイズ" => ManagedFileColumn.Size,
            "種別" => ManagedFileColumn.Kind,
            "アップロード済み" => ManagedFileColumn.Uploaded,
            "GSP" => ManagedFileColumn.Gsp,
            _ => null,
        };

        if (column is { } c)
        {
            _vm.SortBy(c);
        }
    }

    // 選択行数を VM に伝える（GSP 抽出ボタンの活性条件）。
    private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.SelectedCount = FileList.SelectedItems.Count;
        }
    }

    // 行のダブルクリックで既定アプリ（プレーヤー）で開く。
    private void FileList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_vm is not null && FileList.SelectedItem is ManagedFileViewModel file && _vm.OpenFileCommand.CanExecute(file))
        {
            _vm.OpenFileCommand.Execute(file);
        }
    }
}
