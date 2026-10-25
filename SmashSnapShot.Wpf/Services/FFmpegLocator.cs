using System.Diagnostics;
using System.IO;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// FFmpeg/ffprobe の実行ファイルを解決する。
/// 配布を想定し、exeと同じフォルダ（または ffmpeg サブフォルダ）の同梱版を最優先し、
/// 無ければ PATH 上のものを使う。アプリの起動後に置かれた場合も見つけられるよう、参照のたびに探し直す
/// （初回ガイド・設定の「もう一度確認」）。
/// </summary>
public static class FFmpegLocator
{
    public static string FFmpegPath => Locate("ffmpeg");
    public static string FFprobePath => Locate("ffprobe");

    /// <summary>実際に使われる ffmpeg.exe のフルパス（アプリの隣・ffmpeg サブフォルダ・PATH の順）。見つからなければ null。</summary>
    public static string? ResolveFFmpegFullPath()
    {
        var located = Locate("ffmpeg");
        if (Path.IsPathRooted(located))
        {
            return located;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        return path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(dir => { try { return Path.Combine(dir, "ffmpeg.exe"); } catch (ArgumentException) { return null; } })
            .FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// 起動した FFmpeg/ffprobe 子プロセスの優先度を BelowNormal に下げる。
    /// 重い処理中も前面アプリ（と自アプリのUI）を優先させ、CPUを占有しすぎないようにする。
    /// CPUが空いている間はこれまで通りほぼ全部使い、他が必要としたときだけ自動的に譲る（適応的）。
    /// </summary>
    public static void LowerPriority(Process process)
    {
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch { /* すでに終了している等は無視 */ }
    }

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
