using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// FFmpeg/ffprobe の実行ファイルを解決する。
/// 配布を想定し、exeと同じフォルダ（または ffmpeg サブフォルダ）の同梱版を最優先し、
/// 無ければ PATH 上のものを使う。
/// </summary>
public static class FFmpegLocator
{
    public static string FFmpegPath { get; } = Locate("ffmpeg");
    public static string FFprobePath { get; } = Locate("ffprobe");

    private static string Locate(string name)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, $"{name}.exe"),
            Path.Combine(AppContext.BaseDirectory, "ffmpeg", $"{name}.exe"),
        };
        return candidates.FirstOrDefault(File.Exists) ?? name;
    }

    /// <summary>FFmpegが実行可能か確認する（起動時チェック用）</summary>
    public static async Task<bool> IsAvailableAsync()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(FFmpegPath)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-version");
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return false;
            await p.WaitForExitAsync();
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
