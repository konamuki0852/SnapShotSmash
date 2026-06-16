using System.Windows;

namespace SmashSnapShot.Wpf.Services;

/// <summary>ウィンドウの位置・サイズ・最大化状態（設定に永続化する）。</summary>
public class WindowPlacement
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool Maximized { get; set; }
}

/// <summary>ウィンドウの位置・サイズを記憶/復元するヘルパー。</summary>
public static class WindowPlacementService
{
    /// <summary>保存済みの位置・サイズを適用する（コンストラクタで呼ぶ）。</summary>
    public static void Apply(Window window, string key)
    {
        var p = AppSettings.Instance.GetWindowPlacement(key);
        if (p is null || p.Width < 200 || p.Height < 150) return;

        window.Width = p.Width;
        window.Height = p.Height;

        // モニタ構成が変わって画面外に出ないよう、仮想画面内に収まる場合のみ位置を復元
        double vx = SystemParameters.VirtualScreenLeft, vy = SystemParameters.VirtualScreenTop;
        double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
        if (p.Left >= vx && p.Top >= vy && p.Left + p.Width <= vx + vw && p.Top + p.Height <= vy + vh)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = p.Left;
            window.Top = p.Top;
        }

        if (p.Maximized) window.WindowState = WindowState.Maximized;
    }

    /// <summary>現在の位置・サイズを保存する（Closing で呼ぶ）。</summary>
    public static void Save(Window window, string key)
    {
        var maximized = window.WindowState == WindowState.Maximized;
        // 最大化時も通常表示のサイズ(RestoreBounds)を保存する
        var b = window.RestoreBounds;
        if (b.Width < 1 || b.Height < 1)
            b = new Rect(window.Left, window.Top, window.Width, window.Height);

        AppSettings.Instance.SetWindowPlacement(key, new WindowPlacement
        {
            Left = b.Left, Top = b.Top, Width = b.Width, Height = b.Height, Maximized = maximized
        });
        AppSettings.Instance.Save();
    }
}
