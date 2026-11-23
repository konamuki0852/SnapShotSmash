namespace SmashSnapShot.Wpf.Models;

/// <summary>区間の分類（試合か）と録画内の番号。</summary>
public readonly record struct SegmentClass(bool IsMatch, int? MatchNo);

/// <summary>解析の規則（PRC-03/09/15。純粋ロジック）。</summary>
public static class AnalysisRules
{
    /// <summary>試合開始からキャラ判定に使う基準時刻（秒。サムネと同じく VS 画面が映る位置）。</summary>
    public const double VsCardOffsetSeconds = 3.0;

    /// <summary>
    /// 試合とみなす長さを超える区間を試合とし、時刻順に 1 から番号を振る。番号は保存しない試合を含めて固定する
    /// （ファイル名の番号と一致させるため）。
    /// </summary>
    public static IReadOnlyList<SegmentClass> Classify(IReadOnlyList<(double Start, double End)> segments, int battleMinSeconds)
    {
        var result = new SegmentClass[segments.Count];
        var next = 1;
        for (var i = 0; i < segments.Count; i++)
        {
            var isMatch = segments[i].End - segments[i].Start > battleMinSeconds;
            result[i] = new SegmentClass(isMatch, isMatch ? next++ : null);
        }

        return result;
    }

    /// <summary>先頭の余りとして認める最大（秒）。これより大きい差は録画の取り違え等とみなし 0 にする。</summary>
    public const double MaxClipLeadSeconds = 10.0;

    /// <summary>
    /// 試合ファイルの先頭の余り（秒。PRC-15・NFR-12）。試合ファイルは開始直前のキーフレームから切り出すので、試合の開始は
    /// ファイルの先頭からこの秒数だけ後ろにある（＝ファイルの長さ − (終了 − 開始)）。開始・終了が分からない（v1.x から移した）試合は 0。
    /// </summary>
    public static double ClipLeadSeconds(double clipDurationSec, double? startSec, double? endSec)
    {
        if (startSec is not double start || endSec is not double end || end <= start || clipDurationSec <= 0)
        {
            return 0;
        }

        var lead = clipDurationSec - (end - start);
        return lead is > 0 and <= MaxClipLeadSeconds ? lead : 0;
    }

    /// <summary>1P＝自分・2P＝相手。1P が読めず自分キャラの既定があればそれを使う。</summary>
    public static (string? My, string? Opponent) ResolveFighters(string? left, string? right, string? defaultMyFighter) =>
        (string.IsNullOrWhiteSpace(left) ? NullIfBlank(defaultMyFighter) : left, NullIfBlank(right));

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
