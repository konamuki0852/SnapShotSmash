using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>保存先に同名のファイルがあるときの方針（ERR-14 で利用者が選ぶ）。</summary>
public enum ConflictPolicy
{
    /// <summary>上書きする。</summary>
    Overwrite,

    /// <summary>別の名前で保存する（録画名の後ろに「 (2)」等を付ける）。</summary>
    Rename,

    /// <summary>その試合を保存しない。</summary>
    Skip,
}

/// <summary>保存する試合 1 件（確認画面で確定した試合情報と出力先）。</summary>
public sealed record SaveItem(AnalyzedSegment Segment, MatchInfo Info, string TargetPath);

/// <summary>保存の計画（出力フォルダ・各試合の出力先・同名のある出力先・必要な容量の見積もり）。</summary>
public sealed record SavePlan(string Folder, IReadOnlyList<SaveItem> Items, IReadOnlyList<string> Conflicts, long RequiredBytes);

/// <summary>
/// 保存ジョブを投入する前の計画（PRC-05 前段・PRC-06・PRC-16）。出力名はファイル名規則から作り、同名の確認と容量の見積もりを出す。
/// ファイルの有無は呼び出し側が渡す関数で調べる（テストしやすくするため）。
/// </summary>
public static class SavePlanner
{
    /// <summary>見積もりに足す余裕（コンテナの差・サムネ埋め込みの分）。</summary>
    public const double SizeMargin = 1.05;

    /// <summary>
    /// 計画を作る。<paramref name="folderOverride"/> は「保存のたびに保存先を確認する」で選んだフォルダ（無ければ録画日のフォルダ）。
    /// </summary>
    public static SavePlan Create(AnalysisResult analysis, IReadOnlyList<(AnalyzedSegment Segment, MatchInfo Info)> selected,
        string saveRoot, string? fileNamePattern, string? folderOverride, Func<string, bool> fileExists)
    {
        var folder = folderOverride ?? SavePathRule.FolderFor(saveRoot, SaveKind.Cut, analysis.Recording.RecordedAt);
        var items = selected
            .Select(s => new SaveItem(s.Segment, s.Info, Target(saveRoot, folder, folderOverride is not null,
                FileNameBuilder.Build(fileNamePattern, analysis.Recording.Name, s.Segment.MatchNo ?? 0, s.Info.Gsp, s.Info.Outcome))))
            .ToList();
        var conflicts = items.Select(i => i.TargetPath).Where(fileExists).ToList();
        var required = EstimateBytes(analysis.Recording.SizeBytes, analysis.Recording.DurationSec, items.Select(i => i.Segment.DurationSec));
        return new SavePlan(folder, items, conflicts, required);
    }

    /// <summary>同名がある試合に方針を当てた計画を返す（同名が無ければそのまま）。</summary>
    public static SavePlan ApplyPolicy(SavePlan plan, ConflictPolicy policy, AnalysisResult analysis, string? fileNamePattern,
        Func<string, bool> fileExists)
    {
        if (plan.Conflicts.Count == 0 || policy == ConflictPolicy.Overwrite)
        {
            return plan with { Conflicts = [] };
        }

        var conflicted = new HashSet<string>(plan.Conflicts, StringComparer.OrdinalIgnoreCase);
        if (policy == ConflictPolicy.Skip)
        {
            return plan with { Items = [.. plan.Items.Where(i => !conflicted.Contains(i.TargetPath))], Conflicts = [] };
        }

        var used = new HashSet<string>(plan.Items.Select(i => i.TargetPath), StringComparer.OrdinalIgnoreCase);
        var items = plan.Items.Select(item =>
        {
            if (!conflicted.Contains(item.TargetPath))
            {
                return item;
            }

            for (var n = 2; ; n++)
            {
                var name = FileNameBuilder.Build(fileNamePattern, $"{analysis.Recording.Name} ({n})", item.Segment.MatchNo ?? 0,
                    item.Info.Gsp, item.Info.Outcome);
                var path = Path.Combine(Path.GetDirectoryName(item.TargetPath)!, name);
                if (!fileExists(path) && used.Add(path))
                {
                    return item with { TargetPath = path };
                }
            }
        }).ToList();
        return plan with { Items = items, Conflicts = [] };
    }

    /// <summary>
    /// 保存する区間に番号を付ける（PRC-03）。試合は録画内の番号のまま、試合以外の区間は録画内の最大の試合番号の後ろから
    /// 時刻順に振る（試合 DB の番号は録画内で一意・1 以上のため）。並びは <paramref name="chosen"/> のまま。
    /// </summary>
    public static IReadOnlyList<AnalyzedSegment> WithSaveNumbers(AnalysisResult analysis, IEnumerable<AnalyzedSegment> chosen)
    {
        var list = chosen.ToList();
        var next = analysis.Matches.Select(m => m.MatchNo ?? 0).DefaultIfEmpty(0).Max();
        var extra = list.Where(s => s.MatchNo is null).OrderBy(s => s.StartSec).ToDictionary(s => s.Index, _ => ++next);
        return [.. list.Select(s => s.MatchNo is null ? s with { MatchNo = extra[s.Index] } : s)];
    }

    /// <summary>必要な容量の見積もり＝Σ（録画サイズ × 試合の長さ ÷ 録画の長さ）× 余裕。分からなければ 0。</summary>
    public static long EstimateBytes(long? recordingSize, double? recordingDuration, IEnumerable<double> durations)
    {
        if (recordingSize is not long size || recordingDuration is not double total || total <= 0)
        {
            return 0;
        }

        return (long)(durations.Sum(d => size * d / total) * SizeMargin);
    }

    private static string Target(string saveRoot, string folder, bool overridden, string fileName) =>
        overridden ? Path.Combine(folder, Path.GetFileName(fileName)) : SavePathRule.CombineInside(saveRoot, folder, fileName);
}
