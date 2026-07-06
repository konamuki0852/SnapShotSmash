using System.Windows;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>YouTube アップロード画面（SCR-11）。指定動画をタイトル等を付けて投稿する。</summary>
public partial class YouTubeUploadWindow : Window
{
    public YouTubeUploadWindow(string filePath)
    {
        InitializeComponent();
        DataContext = new YouTubeUploadViewModel(filePath);
    }
}
