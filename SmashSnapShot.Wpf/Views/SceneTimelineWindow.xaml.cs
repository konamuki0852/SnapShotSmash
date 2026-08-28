using System.Windows;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Wpf.Views;

/// <summary>
/// シーン一覧の「タイムライン表示」（SCR-12）。各シーンを元動画内の時刻に比例した位置・幅で 1 行に並べ、
/// その下に時刻目盛りを出す。選択状態は元のレビュー画面（SCR-01 Review）と <see cref="SceneViewModel"/> を共有する。
/// </summary>
public partial class SceneTimelineWindow : Window
{
    public SceneTimelineWindow(IEnumerable<SceneViewModel> scenes)
    {
        InitializeComponent();
        DataContext = new SceneTimelineViewModel(scenes);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
