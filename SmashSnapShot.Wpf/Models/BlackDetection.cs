using System.Globalization;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>ffmpeg blackdetect が出力した暗転区間（秒。走査ウィンドウ先頭からの相対）。</summary>
public readonly record struct BlackInterval(double StartSec, double EndSec)
{
    /// <summary>暗転の継続長（秒）。</summary>
    public double DurationSec => EndSec - StartSec;
}

/// <summary>
/// 映像の暗転検出（ffmpeg blackdetect）の出力を解析し、暗転の中点＝カット点を求める純粋ロジック。
/// 無音がほぼ無い短い暗転（待機→対戦の直前など）を、無音検出の補助として拾うために使う。
/// blackdetect は各暗転区間を「<c>black_start:X black_end:Y black_duration:Z</c>」の1行で出力する。
/// </summary>
public static partial class BlackDetection
{
    [GeneratedRegex(@"black_start:\s*(-?\d+(?:\.\d+)?)\s+black_end:\s*(\d+(?:\.\d+)?)")]
    private static partial Regex BlackRegex();

    /// <summary>ffmpeg の stderr から暗転区間（相対秒）を取り出す。</summary>
    public static List<BlackInterval> Parse(string? ffmpegStderr)
    {
        var result = new List<BlackInterval>();
        if (string.IsNullOrEmpty(ffmpegStderr))
        {
            return result;
        }

        foreach (Match m in BlackRegex().Matches(ffmpegStderr))
        {
            var s = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var e = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            if (e > s)
            {
                result.Add(new BlackInterval(s, e));
            }
        }

        return result;
    }

    /// <summary>
    /// 暗転区間からカット点（各区間の中点）を求める。各区間に <paramref name="offsetSec"/>（走査ウィンドウの開始絶対秒）を
    /// 足して絶対秒にし、近接する区間（間隔が <paramref name="mergeGapSeconds"/> 以内）は 1 つに結合してから中点を採る。
    /// </summary>
    public static List<TimeSpan> ToCutPoints(IEnumerable<BlackInterval> blacks, double offsetSec, double mergeGapSeconds)
    {
        ArgumentNullException.ThrowIfNull(blacks);

        var sorted = blacks
            .Where(b => b.EndSec > b.StartSec)
            .Select(b => new BlackInterval(b.StartSec + offsetSec, b.EndSec + offsetSec))
            .OrderBy(b => b.StartSec)
            .ToList();

        var cuts = new List<TimeSpan>();
        double start = 0, end = 0;
        var open = false;

        foreach (var b in sorted)
        {
            if (!open)
            {
                start = b.StartSec;
                end = b.EndSec;
                open = true;
            }
            else if (b.StartSec - end <= mergeGapSeconds)
            {
                end = Math.Max(end, b.EndSec);
            }
            else
            {
                cuts.Add(TimeSpan.FromSeconds((start + end) / 2));
                start = b.StartSec;
                end = b.EndSec;
            }
        }

        if (open)
        {
            cuts.Add(TimeSpan.FromSeconds((start + end) / 2));
        }

        return cuts;
    }
}
