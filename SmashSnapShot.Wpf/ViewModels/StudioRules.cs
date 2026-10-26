using System.Globalization;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>ショートスタジオ（SCR-17）の決まりごと。純粋ロジック。</summary>
public static class StudioRules
{
    /// <summary>試合から開いたときのコメントの文（前の動画の文字は残さず、試合の値が入る差し込みの語にする）。</summary>
    public static IReadOnlyList<string> MatchCommentTemplates { get; } = [$"{TokenResolver.Opponent}戦", $"世界戦闘力: {TokenResolver.Gsp}"];

    /// <summary>ショートの出力フォルダ（<c>{保存ルート}\ショート\{年}\{月}\{日}</c>。日付は元の録画日）。</summary>
    public static string OutputFolder(string saveRoot, DateTime recordedAt) => SavePathRule.FolderFor(saveRoot, SaveKind.Short, recordedAt);

    /// <summary>ツイート用タグ（「#スマブラSP #自分 #相手」。分からないキャラは「(キャラ)」）。</summary>
    public static string Tags(string? myFighter, string? opponentFighter)
    {
        static string Tag(string? name) => string.IsNullOrWhiteSpace(name) ? "(キャラ)" : name.Trim();
        return $"#スマブラSP #{Tag(myFighter)} #{Tag(opponentFighter)}";
    }

    /// <summary>
    /// 「続けて次の勝ち試合のショートを作る」の候補。同じ録画のショート未作成の勝ち試合（<paramref name="candidates"/>）から、
    /// 今の試合と、この起動中に書き出しを始めた試合と、ファイルの無い試合を除き、今の試合より後の番号を優先して選ぶ。
    /// </summary>
    public static MatchRecord? NextCandidate(IReadOnlyList<MatchRecord> candidates, MatchRecord current, IReadOnlySet<long> started,
        Func<string, bool> fileExists)
    {
        var usable = candidates
            .Where(c => c.Id != current.Id && !started.Contains(c.Id) && fileExists(c.ClipPath))
            .OrderBy(c => c.MatchNo)
            .ToList();
        return usable.FirstOrDefault(c => c.MatchNo > current.MatchNo) ?? usable.FirstOrDefault();
    }

    /// <summary>候補の表示（「#052 ダークサムス戦」）。</summary>
    public static string MatchLabel(MatchRecord match) =>
        $"#{match.MatchNo:000} {match.Info.OpponentFighter ?? "相手不明"}戦";

    /// <summary>時刻の表示（「3:10」）。</summary>
    public static string Time(double seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes}:{span.Seconds:00}");
    }

    /// <summary>出力ファイル名を整える（使えない文字を除き、拡張子を .mp4 にそろえる）。</summary>
    public static string NormalizeFileName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        if (trimmed.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }

        return Models.ShortForm.ExportFileName.Sanitize(trimmed) + ".mp4";
    }
}
