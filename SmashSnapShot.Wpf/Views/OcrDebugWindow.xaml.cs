using System.Windows;
using System.Windows.Input;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Views;

/// <summary>OCR の確認（SCR-06）: 1P・2P で読み取った文字と、前処理の画像（名前バンドの元画像・白文字2値化後）を並べる。</summary>
public partial class OcrDebugWindow : Window
{
    public OcrDebugWindow(OcrCheckReport report)
    {
        InitializeComponent();
        LeftText.Text = Describe(report.Left);
        RightText.Text = Describe(report.Right);
        Items.ItemsSource = report.Images;
    }

    private static string Describe(IReadOnlyList<string> words) => words.Count == 0 ? "（読み取れませんでした）" : string.Join(" ", words);

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
