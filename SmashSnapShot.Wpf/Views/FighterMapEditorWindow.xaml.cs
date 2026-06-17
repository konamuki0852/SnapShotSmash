using System.Windows;
using System.Windows.Input;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>OCR認識文字→日本語キャラ名の割り当てマップを編集するウィンドウ。</summary>
public partial class FighterMapEditorWindow : Window
{
    public FighterMapEditorWindow()
    {
        InitializeComponent();
        DataContext = new FighterMapEditorViewModel();
    }

    // Enter で行を追加（連続入力しやすく）。Esc はキャンセル（IsCancel）に委譲。
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is FighterMapEditorViewModel vm)
        {
            vm.AddCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        ((FighterMapEditorViewModel)DataContext).Persist();
        DialogResult = true;
        Close();
    }
}
