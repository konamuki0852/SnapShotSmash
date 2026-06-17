using System.Windows;
using System.Windows.Input;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Views;

/// <summary>OCR前処理（名前バンドの元画像・白文字2値化後）を並べて確認するデバッグウィンドウ。</summary>
public partial class OcrDebugWindow : Window
{
    public OcrDebugWindow(IReadOnlyList<OcrDebugImage> images)
    {
        InitializeComponent();
        Items.ItemsSource = images;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
