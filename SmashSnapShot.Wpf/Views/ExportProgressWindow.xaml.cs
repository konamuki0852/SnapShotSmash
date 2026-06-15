using System.ComponentModel;
using System.Windows;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>書き出し中の進捗を表示するモーダルウィンドウ。処理中は閉じられない。</summary>
public partial class ExportProgressWindow : Window
{
    public ExportProgressWindow()
    {
        InitializeComponent();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        // 書き出し中は閉じさせない
        if (DataContext is ShortFormEditorViewModel vm && vm.IsExporting)
            e.Cancel = true;
    }
}
