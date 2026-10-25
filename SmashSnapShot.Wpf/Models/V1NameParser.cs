using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>v1.x の試合ファイル名を分解した結果。読めない部分は null。</summary>
public sealed record V1NameParts(string RecordingName, int? MatchNo, long? Gsp, MatchOutcome? Outcome);

/// <summary>
/// v1.x で作った試合ファイルの名前から、録画名・番号・世界戦闘力・勝敗を取り出す（PRC-20。純粋ロジック）。
/// 名前の末尾から順に「勝敗 → 世界戦闘力 → 番号」を外し、残りを録画名とする。旧形式の時刻接頭辞（yyyyMMdd_HHmmss_）は外す。
/// </summary>
public static partial class V1NameParser
{
    [GeneratedRegex(@"_(?<v>[WL])$", RegexOptions.IgnoreCase)]
    private static partial Regex OutcomePart();

    // 世界戦闘力は DB の範囲（7〜8 桁）だけを受け付ける。v1.x の抽出形式 `_GSP{数字}` と保存時形式 `_{数字}`。
    [GeneratedRegex(@"_(?:GSP)?(?<v>\d{7,8})$", RegexOptions.IgnoreCase)]
    private static partial Regex GspPart();

    // 番号は `_{3〜4 桁}` または旧形式の `_match_{数字}`。
    [GeneratedRegex(@"_(?:match_)?(?<v>\d{3,4})$", RegexOptions.IgnoreCase)]
    private static partial Regex NumberPart();

    // 旧形式の時刻接頭辞 "20260823_175955_"。
    [GeneratedRegex(@"^\d{8}_\d{6}_")]
    private static partial Regex OldTimestampPrefix();

    /// <summary>ファイル名（パス可）を分解する。</summary>
    public static V1NameParts Parse(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);

        MatchOutcome? outcome = null;
        var m = OutcomePart().Match(stem);
        if (m.Success)
        {
            outcome = string.Equals(m.Groups["v"].Value, "W", StringComparison.OrdinalIgnoreCase) ? MatchOutcome.Win : MatchOutcome.Lose;
            stem = stem[..m.Index];
        }

        long? gsp = null;
        m = GspPart().Match(stem);
        if (m.Success)
        {
            gsp = long.Parse(m.Groups["v"].Value, CultureInfo.InvariantCulture);
            stem = stem[..m.Index];
        }

        int? number = null;
        m = NumberPart().Match(stem);
        if (m.Success)
        {
            var value = int.Parse(m.Groups["v"].Value, CultureInfo.InvariantCulture);
            if (value >= 1)
            {
                number = value;
            }

            stem = stem[..m.Index];
        }

        stem = OldTimestampPrefix().Replace(stem, "");
        return new V1NameParts(stem.Length == 0 ? "video" : stem, number, gsp, outcome);
    }
}
