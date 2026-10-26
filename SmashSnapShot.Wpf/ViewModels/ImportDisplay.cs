using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>取り込み画面（SCR-14）の行の表示文言。純粋ロジック。</summary>
public static class ImportDisplay
{
    /// <summary>録画の長さ（常に 時:分:秒。例 1:42:10・0:41:02）。</summary>
    public static string Duration(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, Math.Round(seconds)));
        return $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}";
    }

    /// <summary>行の副題（「2.4 GB ・ 1:42:10」）。分からない項目は省く。</summary>
    public static string Meta(long? sizeBytes, double? durationSec)
    {
        var parts = new List<string>();
        if (sizeBytes is long size)
        {
            parts.Add(FileSizeFormat.Humanize(size));
        }

        if (durationSec is double duration)
        {
            parts.Add(Duration(duration));
        }

        return string.Join(" ・ ", parts);
    }

    /// <summary>勝敗の内訳（「30 勝 21 敗 1 判定不可」。判定不可は 1 件以上のときだけ）。</summary>
    public static string Breakdown(int wins, int losses, int unknown) =>
        unknown > 0 ? $"{wins} 勝 {losses} 敗 {unknown} 判定不可" : $"{wins} 勝 {losses} 敗";

    /// <summary>解析の結果（「52 試合を検出（30 勝 21 敗 1 判定不可）」）。</summary>
    public static string AnalysisSummary(int matches, int wins, int losses) =>
        matches == 0
            ? "試合が見つかりませんでした（確認画面の「検出の調整」で再解析できます）"
            : $"{matches} 試合を検出（{Breakdown(wins, losses, matches - wins - losses)}）";

    /// <summary>保存済みの録画の要約（「20 試合（12 勝 8 敗）」）。勝敗が 1 件も無い（v1.x から移した等）ときは件数だけ。</summary>
    public static string SavedSummary(int matches, int wins, int losses) =>
        wins + losses == 0 ? $"{matches} 試合" : $"{matches} 試合（{Breakdown(wins, losses, matches - wins - losses)}）";
}
