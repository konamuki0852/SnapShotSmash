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

    /// <summary>「別の動画を編集」が押されたか（呼び出し元が次の動画を開く）。</summary>
    public bool EditAnother { get; private set; }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void EditAnother_Click(object sender, RoutedEventArgs e)
    {
        EditAnother = true;
        Close();
    }

    private void Window_Closing(object sender, CancelEventArgs e)
    {
        // 書き出し中は閉じさせない
        if (DataContext is ShortFormEditorViewModel vm && vm.IsExporting)
            e.Cancel = true;
    }
}
