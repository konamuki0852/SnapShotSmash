using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Jobs;

/// <summary>解析した区間 1 つ（ENT-05）。試合なら番号と、映像から判定した試合情報を持つ。</summary>
public sealed record AnalyzedSegment(int Index, double StartSec, double EndSec, bool IsMatch, int? MatchNo, string ThumbPath, MatchInfo Info)
{
    public double DurationSec => EndSec - StartSec;
}

/// <summary>
/// 録画 1 本の解析結果（確認待ちの間だけメモリに持つ。ENT-05）。サムネ等の作業ファイルは <see cref="Cleanup"/> で消す。
/// </summary>
public sealed class AnalysisResult(RecordingEntry recording, IReadOnlyList<AnalyzedSegment> segments, DetectionParameters parameters,
    VideoProcessingService workOwner)
{
    /// <summary>元の録画（保存時に試合 DB へ登録する内容）。</summary>
    public RecordingEntry Recording { get; } = recording;

    /// <summary>区間（時刻順。試合と試合以外）。</summary>
    public IReadOnlyList<AnalyzedSegment> Segments { get; } = segments;

    /// <summary>解析に使った検出パラメータ。</summary>
    public DetectionParameters Parameters { get; } = parameters;

    /// <summary>ゲーム音の音声トラック（0 始まり）。保存する試合ファイルの先頭のトラックにする。</summary>
    public int GameAudioTrack { get; } = workOwner.GameAudioTrack;

    /// <summary>元の録画の音声トラックの数。</summary>
    public int AudioTrackCount { get; } = workOwner.AudioTrackCount;

    /// <summary>試合の区間だけ。</summary>
    public IEnumerable<AnalyzedSegment> Matches => Segments.Where(s => s.IsMatch);

    /// <summary>サムネ等の作業ファイルを消す（保存し終えたとき・解析し直すとき・捨てるとき）。</summary>
    public void Cleanup() => workOwner.CleanupWorkDir();
}
