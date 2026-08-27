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
    /// 無音区間からカット点（各区間の中点）を求める。近接する区間（間隔が <paramref name="mergeGapSeconds"/> 以内）は
    /// 1 つの切れ目として結合する（同一の暗転が音声の細かな揺れで複数区間に割れて検出されるため）。
    /// </summary>
    public static List<TimeSpan> ToCutPoints(IEnumerable<SilenceInterval> silences, double mergeGapSeconds)
    {
        ArgumentNullException.ThrowIfNull(silences);

        var sorted = silences.Where(s => s.EndSec > s.StartSec).OrderBy(s => s.StartSec).ToList();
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
