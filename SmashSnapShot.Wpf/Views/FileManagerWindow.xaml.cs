using System.Windows;
using System.Windows.Controls;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>ファイル管理画面（SCR-08）。作成動画の一覧・ソート・サムネ・アップロード状態を扱う。</summary>
public partial class FileManagerWindow : Window
{
    private readonly FileManagerViewModel _vm;

    public FileManagerWindow()
    {
        InitializeComponent();
        Services.WindowPlacementService.Apply(this, "FileManager");
        Closing += (_, _) => Services.WindowPlacementService.Save(this, "FileManager");
        _vm = (FileManagerViewModel)DataContext;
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
            _ => null,
        };

        if (column is { } c)
        {
            _vm.SortBy(c);
        }
    }

    // 行のダブルクリックで既定アプリ（プレーヤー）で開く。
    private void FileList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (FileList.SelectedItem is ManagedFileViewModel file && _vm.OpenFileCommand.CanExecute(file))
        {
            _vm.OpenFileCommand.Execute(file);
        }
    }
}
