using System.Globalization;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>ffmpeg silencedetect が出力した無音区間（秒）。</summary>
public readonly record struct SilenceInterval(double StartSec, double EndSec)
{
    /// <summary>無音の継続長（秒）。</summary>
    public double DurationSec => EndSec - StartSec;
}

/// <summary>
/// 音声の無音検出（ffmpeg silencedetect）の出力を解析し、試合の切れ目＝カット点（無音の中点）を求める純粋ロジック。
/// スマブラは試合の境目（暗転）で音声がゼロ近傍まで落ち、試合中の BGM は落ちない性質を利用する（映像の暗転検出を代替）。
/// </summary>
public static partial class SilenceDetection
{
    [GeneratedRegex(@"silence_start:\s*(-?\d+(?:\.\d+)?)")]
    private static partial Regex StartRegex();

    [GeneratedRegex(@"silence_end:\s*(\d+(?:\.\d+)?)")]
    private static partial Regex EndRegex();

    /// <summary>
    /// ffmpeg の stderr から無音区間を取り出す。silence_start / silence_end は出現順に交互に出るためその順でペア化する
    /// （末尾に対となる end を欠く start があれば捨てる）。
    /// </summary>
    public static List<SilenceInterval> Parse(string? ffmpegStderr)
    {
        var result = new List<SilenceInterval>();
        if (string.IsNullOrEmpty(ffmpegStderr))
        {
            return result;
        }

        var starts = StartRegex().Matches(ffmpegStderr)
            .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        var ends = EndRegex().Matches(ffmpegStderr)
            .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();

        var n = Math.Min(starts.Count, ends.Count);
        for (var i = 0; i < n; i++)
        {
            if (ends[i] > starts[i])
            {
                result.Add(new SilenceInterval(starts[i], ends[i]));
            }
        }

        return result;
    }

    /// <summary>
    /// 無音継続の下限（ミリ秒指定）を、フレーム境界に合わせた秒数へ変換する。
    /// 指定ミリ秒を <b>最も近いフレーム数へ切り上げ</b>てから秒に戻す（暗転はフレーム単位のため）。
    /// <paramref name="fps"/> が 0 以下（取得不能）なら、ミリ秒をそのまま秒に換算する（フレーム整合なし）。
    /// <paramref name="holdMs"/> が 0 以下なら 0（足切りなし）を返す。
    /// </summary>
    public static double MsToFrameAlignedSeconds(int holdMs, double fps)
    {
        if (holdMs <= 0) return 0;
        if (fps <= 0) return holdMs / 1000.0;
        var frames = Math.Ceiling(holdMs / 1000.0 * fps);
        return frames / fps;
    }

    /// <summary>
    /// 無音区間からカット点（各区間の中点）を求める。近接する区間（間隔が <paramref name="mergeGapSeconds"/> 以内）は
    /// 1 つの切れ目として結合する（同一の暗転が音声の細かな揺れで複数区間に割れて検出されるため）。
    /// 結合後の無音スパン（先頭 start〜末尾 end）が <paramref name="minMergedSilenceSeconds"/> 秒**未満**の切れ目は採用しない
    /// （極短な誤検出や、待機→対戦のような 0.5 秒未満の暗転での細切れを除外する。既定 0＝足切りなし）。
    /// </summary>
    public static List<TimeSpan> ToCutPoints(IEnumerable<SilenceInterval> silences, double mergeGapSeconds, double minMergedSilenceSeconds = 0)
    {
        ArgumentNullException.ThrowIfNull(silences);

        var sorted = silences.Where(s => s.EndSec > s.StartSec).OrderBy(s => s.StartSec).ToList();
        var cuts = new List<TimeSpan>();
        double start = 0, end = 0;
        var open = false;

        // 結合が確定した1グループを、スパンが下限以上のときだけカット点（中点）として確定する。
        void Flush()
        {
            if (open && end - start >= minMergedSilenceSeconds)
            {
                cuts.Add(TimeSpan.FromSeconds((start + end) / 2));
            }
        }

        foreach (var s in sorted)
        {
            if (!open)
            {
                start = s.StartSec;
                end = s.EndSec;
                open = true;
            }
            else if (s.StartSec - end <= mergeGapSeconds)
            {
                end = Math.Max(end, s.EndSec);
            }
            else
            {
                Flush();
                start = s.StartSec;
                end = s.EndSec;
            }
        }

        Flush();
        return cuts;
    }
}
