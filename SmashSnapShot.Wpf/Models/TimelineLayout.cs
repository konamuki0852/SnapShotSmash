using System.Globalization;

namespace SmashSnapShot.Wpf.Models;

/// <summary>タイムラインの帯の上の位置と幅（表示範囲に対する割合 0〜1）。</summary>
public readonly record struct TimelineSpan(double Left, double Width);

/// <summary>
/// 取り込み結果の確認（SCR-15）の録画全体の帯を描くための計算（PRC-03。純粋ロジック）。
/// 区間を時刻に比例した位置・幅で置き、ズームした表示範囲に合わせて目盛りの間隔を選ぶ。
/// v1.x の SceneTimelineViewModel（固定 8px/秒）を、表示範囲に合わせる割合の計算に置き換えたもの。
/// </summary>
public static class TimelineLayout
{
    /// <summary>短い区間でも見えるようにする最小の幅（表示範囲に対する割合）。</summary>
    public const double MinWidth = 0.002;

    // 目盛りの間隔の候補（秒）。表示範囲に 4〜10 本ほど入る最小のものを選ぶ。
    private static readonly double[] TickCandidates = [10, 30, 60, 120, 300, 600, 900, 1800, 3600, 7200];

    /// <summary>区間 [start, end] を表示範囲 [viewStart, viewEnd] の割合に置く。範囲外にはみ出た分は切る。</summary>
    public static TimelineSpan Place(double startSec, double endSec, double viewStartSec, double viewEndSec)
    {
        var view = viewEndSec - viewStartSec;
        if (view <= 0)
        {
            return new TimelineSpan(0, 0);
        }

        var left = Math.Clamp((startSec - viewStartSec) / view, 0, 1);
        var right = Math.Clamp((endSec - viewStartSec) / view, 0, 1);
        return new TimelineSpan(left, Math.Max(right - left, right > 0 && left < 1 ? MinWidth : 0));
    }

    /// <summary>表示範囲の長さに合う目盛りの間隔（秒）。</summary>
    public static double TickInterval(double viewSec)
    {
        foreach (var candidate in TickCandidates)
        {
            if (viewSec / candidate <= 10)
            {
                return candidate;
            }
        }

        return TickCandidates[^1];
    }

    /// <summary>表示範囲の中の目盛りの時刻（秒。間隔の倍数）。</summary>
    public static IReadOnlyList<double> Ticks(double viewStartSec, double viewEndSec, double interval)
    {
        var ticks = new List<double>();
        if (interval <= 0 || viewEndSec <= viewStartSec)
        {
            return ticks;
        }

        for (var t = Math.Ceiling(viewStartSec / interval) * interval; t <= viewEndSec + 1e-6; t += interval)
        {
            ticks.Add(t);
        }

        return ticks;
    }

    /// <summary>目盛りの表示。録画が 1 時間以上なら H:MM、短ければ M:SS。</summary>
    public static string FormatTick(double sec, double totalSec)
    {
        var t = TimeSpan.FromSeconds(Math.Max(sec, 0));
        return totalSec >= 3600
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalHours}:{t.Minutes:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)t.TotalMinutes}:{t.Seconds:00}");
    }
}
