using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>試合ライブラリ（SCR-16）。カードのクリックで選ぶ（Ctrl で追加・Shift で範囲）。</summary>
public partial class LibraryPageView : UserControl
{
    public LibraryPageView() => InitializeComponent();

    private void Card_Click(object sender, RoutedEventArgs e)
    {
        // カードの中の星（お気に入り）のクリックも上がってくるので、カード自身のクリックだけで選ぶ
        if (!ReferenceEquals(e.OriginalSource, sender)
            || DataContext is not LibraryPageViewModel page || sender is not FrameworkElement { DataContext: LibraryMatchViewModel card })
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        page.Select(card, toggle: modifiers.HasFlag(ModifierKeys.Control), range: modifiers.HasFlag(ModifierKeys.Shift));
    }

    // 一覧の幅に合わせてカードの列数を決める（カード 1 枚 240px ほど）
    private void RowsList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (DataContext is LibraryPageViewModel page && e.NewSize.Width > 0)
        {
            page.SetColumns((int)(e.NewSize.Width / LibraryPageViewModel.CardWidth));
        }
    }

    // 絞り込みのポップアップで選んだら閉じる（Tag に開いた丸ボタンを持たせている）
    private void PopupOption_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ToggleButton toggle })
        {
            toggle.IsChecked = false;
        }
    }
}
