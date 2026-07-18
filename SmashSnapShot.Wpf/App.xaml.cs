using System.Windows;
using MaterialControls;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Material コントロールをダーク配色にする（本アプリのダークテーマに合わせる）。
        // Primary トークンは App.xaml で赤アクセントに上書き済み（直接エントリが優先）。
        MaterialThemeManager.Apply(MaterialTheme.Dark);

        // 過去セッションの一時ファイル残骸を回収
        Task.Run(TempCleanup.CleanupOld);

        DispatcherUnhandledException += (_, args) =>
        {
            AppLog.Error("UnhandledException", args.Exception);
            MessageBox.Show($"予期しないエラーが発生しました:\n{args.Exception.Message}",
                AppPaths.AppName, MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };
    }
}
