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
    /// 無音区間からカット点（各区間の中点）を求める。まず<b>連続した1つの無音区間の長さが
    /// <paramref name="minContinuousSilenceSeconds"/> 秒未満のものを除外</b>し（極短な誤検出や短い暗転での細切れ対策。
    /// 既定 0＝足切りなし）、残った区間のうち近接するもの（間隔が <paramref name="mergeGapSeconds"/> 以内）を
    /// 同一暗転が細かく割れたものとして 1 つに結合し、各切れ目の中点をカット点にする。
    /// ※下限は「結合後スパン」でなく「個々の連続無音長」で見る。非無音のすき間を挟んで短い無音が連なると、
    ///   実際には途切れているのにスパンが下限を超え、下限未満の無音でも切ってしまうため。
    /// </summary>
    public static List<TimeSpan> ToCutPoints(IEnumerable<SilenceInterval> silences, double mergeGapSeconds, double minContinuousSilenceSeconds = 0)
    {
        ArgumentNullException.ThrowIfNull(silences);

        // 連続した1つの無音区間の長さが下限に満たないものはここで捨てる（残りだけを結合対象にする）。
        var sorted = silences
            .Where(s => s.EndSec > s.StartSec && s.EndSec - s.StartSec >= minContinuousSilenceSeconds)
            .OrderBy(s => s.StartSec)
            .ToList();

        var cuts = new List<TimeSpan>();
        double start = 0, end = 0;
        var open = false;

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
                cuts.Add(TimeSpan.FromSeconds((start + end) / 2));
                start = s.StartSec;
                end = s.EndSec;
            }
        }

        if (open)
        {
            cuts.Add(TimeSpan.FromSeconds((start + end) / 2));
        }

        return cuts;
    }
}
