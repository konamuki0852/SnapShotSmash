using System.Globalization;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>差し込みの語に入れる試合の値。無い値は null。</summary>
public sealed record TokenValues(
    string? OpponentFighter = null,
    string? MyFighter = null,
    long? Gsp = null,
    MatchOutcome? Outcome = null,
    DateTime? PlayedAt = null,
    int? MatchNo = null);

/// <summary>
/// ショートの文字・投稿の下書きにある差し込みの語（<c>{相手キャラ}</c> 等）を試合の値に置き換える（PRC-07/12。純粋ロジック）。
/// 値の無い語は空文字に、知らない語はそのまま残す。
/// </summary>
public static partial class TokenResolver
{
    public const string Opponent = "{相手キャラ}";
    public const string Me = "{自分キャラ}";
    public const string Gsp = "{世界戦闘力}";
    public const string GspTenThousands = "{世界戦闘力の万単位}";
    public const string Outcome = "{勝敗}";
    public const string Date = "{日付}";
    public const string Number = "{番号}";

    /// <summary>画面の「差し込む」チップに並べる語（よく使う順）。</summary>
    public static IReadOnlyList<string> InsertableTokens { get; } = [Opponent, Me, Gsp, Outcome, Date];

    [GeneratedRegex(@"\{[^{}]+\}")]
    private static partial Regex TokenPattern();

    /// <summary>テンプレートの差し込みの語を置き換える。</summary>
    public static string Resolve(string? template, TokenValues values)
    {
        if (string.IsNullOrEmpty(template))
        {
            return "";
        }

        return TokenPattern().Replace(template, m => m.Value switch
        {
            Opponent => values.OpponentFighter ?? "",
            Me => values.MyFighter ?? "",
            Gsp => values.Gsp is long g ? g.ToString("N0", CultureInfo.InvariantCulture) : "",
            GspTenThousands => values.Gsp is long g ? (g / 10_000).ToString(CultureInfo.InvariantCulture) : "",
            Outcome => values.Outcome switch
            {
                MatchOutcome.Win => "勝利",
                MatchOutcome.Lose => "敗北",
                _ => "",
            },
            Date => values.PlayedAt is DateTime d ? d.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) : "",
            Number => values.MatchNo is int n ? n.ToString("D3", CultureInfo.InvariantCulture) : "",
            _ => m.Value,
        });
    }

    /// <summary>試合 DB の試合から差し込みの値を作る。</summary>
    public static TokenValues From(MatchRecord match) => new(
        match.Info.OpponentFighter, match.Info.MyFighter, match.Info.Gsp, match.Info.Outcome, match.PlayedAt, match.MatchNo);
}
