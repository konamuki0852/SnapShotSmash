using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Services;

/// <summary>BGM合成の指定（ファイル・使用区間[In,Out]・音量・フェード・ループ可否）。</summary>
public record BgmOptions(
    string Path, double InSec, double OutSec,
    double Volume, double FadeIn, double FadeOut, bool Loop);

/// <summary>ショート動画レンダリング1回分の入力一式（入力動画・オーバーレイ・残す区間・BGM・出力先など）。</summary>
public record ShortFormRenderRequest(
    string InputPath,
    string OverlayPngPath,
    IReadOnlyList<(double Start, double End)> KeepRanges,
    double VideoY,
    double OrigVolume,
    BgmOptions? Bgm,
    int Fps,
    bool UseGpu,
    string OutputPath,
    string? MatchupCardPath)
{
    public double ExpectedDuration => KeepRanges.Sum(r => Math.Max(0, r.End - r.Start));
}

/// <summary>
/// 9:16ショート動画を1回の再エンコードで生成する。
/// 中間カット(複数区間)・黒帯合成・テキストPNGオーバーレイ・BGMミックスを
/// 単一の filter_complex にまとめる。GPU(nvenc)優先、失敗時CPU(x264)へフォールバック。
/// </summary>
public class ShortFormRenderService
{
    private static readonly TimeSpan Timeout = TimeSpan.FromHours(2);

    public async Task RenderAsync(ShortFormRenderRequest req, IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var (exit, err) = await RunAsync(req, useGpu: req.UseGpu, progress, ct);
        if (exit != 0 && req.UseGpu)
            (exit, err) = await RunAsync(req, useGpu: false, progress, ct); // GPU不可ならCPUで再試行

        if (exit != 0)
        {
            var tail = err.Length > 600 ? err[^600..] : err;
            throw new InvalidOperationException($"書き出しに失敗しました: {tail}");
        }
        progress?.Report(100);
    }

    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private string BuildFilterComplex(ShortFormRenderRequest req)
    {
        var sb = new StringBuilder();
        int k = req.KeepRanges.Count;

        // 入力インデックス: 0=映像, 1=テキストPNG, [2=対戦カードPNG], [次=BGM]
        const int textIdx = 1;
        int matchupIdx = req.MatchupCardPath != null ? 2 : -1;
        int bgmIdx = req.Bgm != null ? (matchupIdx >= 0 ? 3 : 2) : -1;

        // 映像: 先頭でfpsによりCFR化してからtrim→concat。
        // VFR録画でも時間軸が一定になり、音声(CBR)とずれない。
        var fps = req.Fps.ToString(CultureInfo.InvariantCulture);
        sb.Append($"[0:v]fps={fps}[vsrc];");
        for (int i = 0; i < k; i++)
        {
            var (s, e) = req.KeepRanges[i];
            sb.Append($"[vsrc]trim={F(s)}:{F(e)},setpts=PTS-STARTPTS[v{i}];");
        }
        for (int i = 0; i < k; i++) sb.Append($"[v{i}]");
        sb.Append($"concat=n={k}:v=1:a=0,scale=1080:-2,pad=1080:1920:0:{F(req.VideoY)}:color=black[base];");

        // テキストPNGを重ね、対戦カードを最前面に（fpsは先頭で適用済み）
        if (matchupIdx >= 0)
        {
            // 対戦カードはコメント帯より前面に。プレビュー(overlayより前面に表示)と重ね順を一致させる。
            // 下端から5px上げる（プレイヤー/端末仕様で外枠に触れる色が滲むのを防ぐ）。
            sb.Append($"[base][{textIdx}:v]overlay=0:0[vtext];");
            sb.Append($"[vtext][{matchupIdx}:v]overlay=x=0:y=H-h-5[outv];");
        }
        else
        {
            sb.Append($"[base][{textIdx}:v]overlay=0:0[outv];");
        }

        // 音声: 同区間でtrim→concat→音量
        for (int i = 0; i < k; i++)
        {
            var (s, e) = req.KeepRanges[i];
            sb.Append($"[0:a]atrim={F(s)}:{F(e)},asetpts=N/SR/TB[a{i}];");
        }
        for (int i = 0; i < k; i++) sb.Append($"[a{i}]");
        // aresampleで音声タイムスタンプを補正し、映像との同期ずれを防ぐ
        sb.Append($"concat=n={k}:v=0:a=1,volume={F(req.OrigVolume)},aresample=async=1:first_pts=0[ga]");

        if (req.Bgm is { } bgm)
        {
            var dur = Math.Max(0, bgm.OutSec - bgm.InSec);
            sb.Append(';');
            sb.Append($"[{bgmIdx}:a]atrim={F(bgm.InSec)}:{F(bgm.OutSec)},asetpts=N/SR/TB,volume={F(bgm.Volume)}");
            if (bgm.FadeIn > 0)
                sb.Append($",afade=t=in:st=0:d={F(bgm.FadeIn)}");
            if (bgm.FadeOut > 0)
                sb.Append($",afade=t=out:st={F(Math.Max(0, dur - bgm.FadeOut))}:d={F(bgm.FadeOut)}");
            sb.Append("[bgm];");
            sb.Append("[ga][bgm]amix=inputs=2:duration=first:dropout_transition=0[outa]");
        }

        return sb.ToString();
    }

    private async Task<(int ExitCode, string Stderr)> RunAsync(
        ShortFormRenderRequest req, bool useGpu, IProgress<int>? progress, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(FFmpegLocator.FFmpegPath)
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        var a = psi.ArgumentList;
        a.Add("-hide_banner"); a.Add("-nostdin");
        a.Add("-protocol_whitelist"); a.Add("file,pipe");
        a.Add("-i"); a.Add(req.InputPath);
        // オーバーレイは1枚画像。overlayフィルタが最後のフレームを動画終端まで保持するため
        // -loop は付けない（付けると無限入力になり終了処理で停滞する）。
        a.Add("-i"); a.Add(req.OverlayPngPath);
        if (req.MatchupCardPath is { } matchup)
        {
            a.Add("-i"); a.Add(matchup);
        }
        if (req.Bgm is { } bgm)
        {
            if (bgm.Loop) { a.Add("-stream_loop"); a.Add("-1"); }
            a.Add("-i"); a.Add(bgm.Path);
        }

        a.Add("-filter_complex"); a.Add(BuildFilterComplex(req));
        a.Add("-map"); a.Add("[outv]");
        a.Add("-map"); a.Add(req.Bgm is null ? "[ga]" : "[outa]");

        if (useGpu)
        {
            a.Add("-c:v"); a.Add("h264_nvenc");
            a.Add("-preset"); a.Add("p5");
            a.Add("-rc"); a.Add("vbr"); a.Add("-cq"); a.Add("23"); a.Add("-b:v"); a.Add("0");
        }
        else
        {
            a.Add("-c:v"); a.Add("libx264");
            a.Add("-preset"); a.Add("medium"); a.Add("-crf"); a.Add("20");
        }
        a.Add("-pix_fmt"); a.Add("yuv420p");
        // CFRを徹底（fpsフィルタで先頭CFR化済み。muxでも固定フレームレートを強制し音ズレを防ぐ）。
        // FFmpeg 5.1以降の -fps_mode を使用（同梱/PATHのFFmpegは8.x想定）。
        a.Add("-fps_mode"); a.Add("cfr");
        a.Add("-c:a"); a.Add("aac"); a.Add("-b:a"); a.Add("192k");
        a.Add("-movflags"); a.Add("+faststart");
        a.Add("-shortest");
        a.Add("-y"); a.Add(req.OutputPath);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpegの起動に失敗しました。");
        FFmpegLocator.LowerPriority(process);
        using var timeoutCts = new CancellationTokenSource(Timeout);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(timeoutCts.Token, ct);

        var sb = new StringBuilder();
        var timeRegex = new Regex(@"time=(\d+):(\d+):(\d+(?:\.\d+)?)");
        var expected = req.ExpectedDuration;
        var buffer = new char[4096];
        var chunk = new StringBuilder();

        try
        {
            int read;
            while ((read = await process.StandardError.ReadAsync(buffer.AsMemory(), cts.Token)) > 0)
            {
                sb.Append(buffer, 0, read);
                chunk.Append(buffer, 0, read);
                var text = chunk.ToString();
                chunk.Clear();

                if (expected > 0)
                {
                    Match? last = null;
                    foreach (Match m in timeRegex.Matches(text)) last = m;
                    if (last is not null)
                    {
                        var t = int.Parse(last.Groups[1].Value) * 3600.0
                              + int.Parse(last.Groups[2].Value) * 60.0
                              + double.Parse(last.Groups[3].Value, CultureInfo.InvariantCulture);
                        progress?.Report(Math.Min(99, (int)(t / expected * 100)));
                    }
                }
            }
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
            throw new InvalidOperationException("書き出しがタイムアウトしました。");
        }

        return (process.ExitCode, sb.ToString());
    }
}
