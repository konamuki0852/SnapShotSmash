using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.Views;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// オーバーレイ(ShortFormOverlay)を1080x1920の透過PNGに焼く。
/// FFmpegはこのPNGを映像の上に1枚重ねるだけ（テキスト描画はWPF側に集約）。
/// UIスレッドで呼ぶこと。
/// </summary>
public static class OverlayImageRenderer
{
    public static string RenderToTempPng(object dataContext)
    {
        var overlay = new ShortFormOverlay { DataContext = dataContext };

        var size = new Size(PresetCatalog.CanvasWidth, PresetCatalog.CanvasHeight);
        overlay.Measure(size);
        overlay.Arrange(new Rect(size));
        overlay.UpdateLayout();

        var rtb = new RenderTargetBitmap(
            PresetCatalog.CanvasWidth, PresetCatalog.CanvasHeight,
            96, 96, PixelFormats.Pbgra32);
        rtb.Render(overlay);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));

        var dir = Path.Combine(Path.GetTempPath(), "SmashSnapShot", "shortform");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"overlay_{Guid.NewGuid():N}.png");
        using var fs = File.Create(path);
        encoder.Save(fs);
        return path;
    }
}
