using System.Globalization;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>試合ライブラリ（SCR-16）の表示文言と行の組み立て。純粋ロジック。</summary>
public static class LibraryDisplay
{
    private static readonly CultureInfo Japanese = CultureInfo.GetCultureInfo("ja-JP");

    /// <summary>録画の見出し（「10/10（金）17:17 の録画」）。</summary>
    public static string RecordingHeader(DateTime recordedAt) =>
        $"{recordedAt.ToString("M/d", CultureInfo.InvariantCulture)}（{recordedAt.ToString("ddd", Japanese)}）{recordedAt.ToString("HH:mm", CultureInfo.InvariantCulture)} の録画";

    /// <summary>
    /// 録画の見出しの要約（「52 試合 ・ 30 勝 21 敗 1 判定不可 ・ GSP 16,364,020 → 16,358,470」）。世界戦闘力は試合順の最初と最後。
    /// </summary>
    public static string GroupSummary(IReadOnlyCollection<MatchRecord> matches)
    {
        var wins = matches.Count(m => m.Info.Outcome == MatchOutcome.Win);
        var losses = matches.Count(m => m.Info.Outcome == MatchOutcome.Lose);
        var text = $"{matches.Count} 試合 ・ {ImportDisplay.Breakdown(wins, losses, matches.Count - wins - losses)}";
        var gsps = matches.OrderBy(m => m.PlayedAt).ThenBy(m => m.MatchNo).Select(m => m.Info.Gsp).OfType<long>().ToList();
        return gsps.Count switch
        {
            0 => text,
            1 => $"{text} ・ 世界戦闘力 {GspParsing.Format(gsps[0])}",
            _ => $"{text} ・ 世界戦闘力 {GspParsing.Format(gsps[0])} → {GspParsing.Format(gsps[^1])}",
        };
    }

    /// <summary>長さ（「4:22」・1 時間以上は「1:02:03」）。</summary>
    public static string Duration(double? seconds)
    {
        if (seconds is not double s)
        {
            return "—";
        }

        var span = TimeSpan.FromSeconds(Math.Max(0, Math.Round(s)));
        return span.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}:{span.Seconds:00}");
    }

    /// <summary>勝率（「58%」。判定不可を除いて計算。分母 0 は「—」）。</summary>
    public static string WinRate(double? rate) => rate is double r ? $"{Math.Round(r * 100):0}%" : "—";

    /// <summary>世界戦闘力の増減（「▲ 42,100」「▼ 1,200」「± 0」）。</summary>
    public static string GspChange(long? change) => change switch
    {
        null => "",
        > 0 => $"▲ {GspParsing.Format(change.Value)}",
        < 0 => $"▼ {GspParsing.Format(-change.Value)}",
        _ => "± 0",
    };

    /// <summary>期間の名前（統計タイルの見出し「今週の試合」等に使う）。</summary>
    public static string PeriodLabel(StatsPeriod? period) => period switch
    {
        StatsPeriod.Today => "今日",
        StatsPeriod.ThisWeek => "今週",
        StatsPeriod.ThisMonth => "今月",
        StatsPeriod.Last30Days => "過去 30 日",
        StatsPeriod.All => "すべて",
        _ => "指定した期間",
    };

    /// <summary>
    /// 一覧の行を作る。試合を <paramref name="columns"/> 個ずつの行にし、<paramref name="group"/> のときは録画が変わるところに見出し行を入れる
    /// （見出しの要約は一覧に出ている試合で数える）。
    /// </summary>
    public static IReadOnlyList<LibraryRow> BuildRows(IReadOnlyList<LibraryMatchViewModel> cards, bool group, int columns)
    {
        var rows = new List<LibraryRow>();
        var groups = group
            ? cards.GroupAdjacent(c => c.Record.RecordingId)
            : [[.. cards]];
        foreach (var members in groups)
        {
            if (members.Count == 0)
            {
                continue;
            }

            if (group)
            {
                var first = members[0].Record;
                rows.Add(new LibraryHeaderRow(RecordingHeader(first.RecordedAt), GroupSummary([.. members.Select(m => m.Record)])));
            }

            for (var i = 0; i < members.Count; i += columns)
            {
                rows.Add(new LibraryCardRow([.. members.Skip(i).Take(columns)]));
            }
        }

        return rows;
    }

    // 隣り合う同じキーをまとめる（並びは保つ）。
    private static List<List<T>> GroupAdjacent<T, TKey>(this IReadOnlyList<T> items, Func<T, TKey> key)
    {
        var groups = new List<List<T>>();
        foreach (var item in items)
        {
            if (groups.Count == 0 || !EqualityComparer<TKey>.Default.Equals(key(groups[^1][0]), key(item)))
            {
                groups.Add([]);
            }

            groups[^1].Add(item);
        }

        return groups;
    }
}

/// <summary>試合一覧の 1 行（録画の見出し、または試合カードの並び）。</summary>
public abstract record LibraryRow;

/// <summary>録画の見出し行。</summary>
public sealed record LibraryHeaderRow(string Title, string Summary) : LibraryRow;

/// <summary>試合カードの行。</summary>
public sealed record LibraryCardRow(IReadOnlyList<LibraryMatchViewModel> Cards) : LibraryRow;
