using System.IO;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>判定し直す項目。</summary>
[Flags]
public enum JudgeItems
{
    None = 0,
    Outcome = 1,
    Gsp = 2,
    Fighters = 4,
    All = Outcome | Gsp | Fighters,
}

/// <summary>判定し直せなかった試合と理由。</summary>
public sealed record RejudgeFailure(long MatchId, int MatchNo, string Message);

/// <summary>
/// 再判定ジョブの結果。<paramref name="Unreadable"/> は世界戦闘力・キャラを読めず以前の値のままにした試合の数、
/// <paramref name="Missing"/> はファイルが見つからず飛ばした試合の数。
/// </summary>
public sealed record RejudgeOutcome(int Changed, int Unchanged, int Unreadable, int Missing, IReadOnlyList<RejudgeFailure> Failures);

/// <summary>
/// 再判定ジョブ（PRC-15 ファイルモード）。保存済みの試合ファイルから勝敗・世界戦闘力・キャラを判定し直し、
/// 試合情報を更新する（名前の部分置換→DB）。世界戦闘力・キャラが読めないときは以前の値を残す（勝敗はマークが無ければ判定不可にする）。
/// </summary>
public sealed class RejudgeMatchesJob(IReadOnlyList<MatchRecord> targets, JudgeItems items, MatchInfoUpdater updater, string? defaultMyFighter)
{
    private readonly WinLoseDetectorService _winLose = new();
    private readonly GspExtractionService _gsp = new();
    private readonly FighterRecognitionService _fighters = new();
    private readonly VideoCutterService _cutter = new();

    /// <summary>ジョブキューで重複を防ぐ対象のキー。</summary>
    public IReadOnlyCollection<string> Keys => [.. targets.SelectMany(m => new[] { $"match:{m.Id}", m.ClipPath })];

    /// <summary>ジョブキューに渡す本体。</summary>
    public async Task<object?> RunAsync(JobContext context)
    {
        var ct = context.Token;
        int changed = 0, unchanged = 0, unreadable = 0, missing = 0;
        var failures = new List<RejudgeFailure>();
        for (var i = 0; i < targets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var match = targets[i];
            context.Progress.Report(new JobProgress((double)i / targets.Count, "判定し直しています", i + 1, targets.Count));
            if (!File.Exists(match.ClipPath))
            {
                missing++;
                continue;
            }

            try
            {
                var (info, lostRead) = await JudgeAsync(match, ct).ConfigureAwait(false);
                unreadable += lostRead ? 1 : 0;
                if (info == match.Info)
                {
                    unchanged++;
                    continue;
                }

                updater.Update(match, info, DateTime.Now);
                changed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLog.Error($"Rejudge #{match.MatchNo}", ex);
                failures.Add(new RejudgeFailure(match.Id, match.MatchNo, FriendlyError.Describe(ex).Summary));
            }
        }

        context.Progress.Report(new JobProgress(1, "判定し直しました", targets.Count, targets.Count));
        return new RejudgeOutcome(changed, unchanged, unreadable, missing, failures);
    }

    private async Task<(MatchInfo Info, bool LostRead)> JudgeAsync(MatchRecord match, CancellationToken ct)
    {
        var info = match.Info;
        var lostRead = false;
        if (items.HasFlag(JudgeItems.Outcome))
        {
            var outcome = await _winLose.DetectOutcomeAsync(match.ClipPath, ct).ConfigureAwait(false);
            info = info with { Outcome = outcome, OutcomeSource = InfoSource.Auto };
        }

        if (items.HasFlag(JudgeItems.Gsp))
        {
            // 世界戦闘力・総合世界戦闘力は読めた方だけ置き換え、読めなかった方は以前の値を残す
            var read = await _gsp.DetectGspAsync(match.ClipPath, ct).ConfigureAwait(false);
            if (read.Gsp is long gsp)
            {
                info = info with { Gsp = gsp, GspSource = InfoSource.Auto };
            }
            else
            {
                lostRead = true;
            }

            if (read.Total is long total)
            {
                info = info with { TotalGsp = total };
            }
        }

        if (items.HasFlag(JudgeItems.Fighters))
        {
            // 試合ファイルは開始直前のキーフレームから切り出してあるので、VS 画面は先頭の余りの分だけ後ろにある
            var clipDuration = await _cutter.GetDurationAsync(match.ClipPath, ct).ConfigureAwait(false);
            var lead = AnalysisRules.ClipLeadSeconds(clipDuration, match.StartSec, match.EndSec);
            var end = clipDuration > 0 ? clipDuration : match.DurationSec ?? AnalysisRules.VsCardOffsetSeconds * 2;
            var (left, right) = await _fighters.RecognizeAsync(match.ClipPath, AnalysisRules.VsCardOffsetSeconds + lead, 0, end, ct).ConfigureAwait(false);
            var (my, opponent) = AnalysisRules.ResolveFighters(left, right, defaultMyFighter);
            if (my is null && opponent is null)
            {
                lostRead = true;
            }
            else
            {
                info = info with
                {
                    MyFighter = my ?? info.MyFighter,
                    OpponentFighter = opponent ?? info.OpponentFighter,
                    FighterSource = InfoSource.Auto,
                };
            }
        }

        return (info, lostRead);
    }
}
