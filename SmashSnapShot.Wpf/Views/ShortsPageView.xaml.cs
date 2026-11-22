using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>ショート一覧（SCR-18）と YouTube に投稿（SCR-11）。タイルのクリックで選び、ダブルクリックで再生する。</summary>
public partial class ShortsPageView : UserControl
{
    public ShortsPageView() => InitializeComponent();

    private ShortsPageViewModel? ViewModel => DataContext as ShortsPageViewModel;

    private void Tile_Click(object sender, RoutedEventArgs e)
    {
        // タイルの中の星（お気に入り）のクリックも上がってくるので、タイル自身のクリックだけで選ぶ
        if (ReferenceEquals(e.OriginalSource, sender) && sender is FrameworkElement { DataContext: ShortTileViewModel tile })
        {
            ViewModel?.Select(tile);
        }
    }

    private void Tile_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // 星を続けて押したときは再生しない
        if (CardInput.IsFromInnerButton(e.OriginalSource as DependencyObject, sender))
        {
            return;
        }

        if (ViewModel is { } page && page.PlayCommand.CanExecute(null))
        {
            page.PlayCommand.Execute(null);
        }
    }

    // タグの入力欄で Enter を押したら追加する
    private void NewTag_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel?.UploadDialog is { } dialog && sender is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            dialog.AddTagCommand.Execute(null);
            e.Handled = true;
        }
    }
}
