using System.Windows;
using System.Windows.Controls;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>作成動画の一覧（種別ごと）。カット動画（SCR-09）／ショート化動画（SCR-10）を1画面で兼ねる。</summary>
public partial class FileManagerWindow : Window
{
    private readonly FileManagerViewModel _vm;

    /// <param name="kind">表示する種別（<see cref="ManagedFileKinds.Cut"/> / <see cref="ManagedFileKinds.Short"/>）。</param>
    public FileManagerWindow(string kind)
    {
        InitializeComponent();
        _vm = new FileManagerViewModel(kind);
        DataContext = _vm;
        Title = _vm.Title;

        // 種別で列を出し分け：ショートは「アップロード済み」、カットは「ショート化済み／ショート化／GSP」
        if (kind == ManagedFileKinds.Short)
        {
            Grid.Columns.Remove(ShortedColumn);
            Grid.Columns.Remove(MakeShortColumn);
            Grid.Columns.Remove(GspColumn);
            Toolbar.Children.Remove(GspButton);
            Toolbar.Children.Remove(GspStatusText);
        }
        else
        {
            Grid.Columns.Remove(UploadedColumn);
            Grid.Columns.Remove(YouTubeColumn);
        }

        Services.WindowPlacementService.Apply(this, "FileManager_" + kind);
        Closing += (_, _) =>
        {
            _vm.CancelGsp();
            Services.WindowPlacementService.Save(this, "FileManager_" + kind);
        };
        Loaded += async (_, _) => await _vm.LoadAsync();
    }

    // 列ヘッダのクリックでその列の昇順/降順ソート（サムネ列は対象外）。
    private void ColumnHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not GridViewColumnHeader header || header.Content is not string title)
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
    private void FileList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        _vm.SelectedCount = FileList.SelectedItems.Count;

    // 行のダブルクリックで既定アプリ（プレーヤー）で開く。
    private void FileList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FileList.SelectedItem is ManagedFileViewModel file && _vm.OpenFileCommand.CanExecute(file))
        {
            _vm.OpenFileCommand.Execute(file);
        }
    }
}
