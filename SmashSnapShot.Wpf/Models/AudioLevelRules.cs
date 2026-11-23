using System.Globalization;
using System.Text.RegularExpressions;

namespace SmashSnapShot.Wpf.Models;

/// <summary>1 本の音声トラックの音量の様子（50ms ごとの最大振幅 dB の中央値と床）。</summary>
/// <param name="MedianDb">音量の中央値（試合中の音量の目安）。</param>
/// <param name="FloorDb">音量の床（0.5 パーセンタイル。試合の切れ目の静けさ＝雑音の高さ）。</param>
public sealed record AudioLevelProfile(double MedianDb, double FloorDb)
{
    /// <summary>無音と試合中の音量の幅。</summary>
    public double SeparationDb => MedianDb - FloorDb;
}

/// <summary>音量の下見の 1 窓（開始時刻と、窓の中の最大振幅 dB）。</summary>
public readonly record struct TimedLevel(double TimeSec, double Db);

/// <summary>切れ目の検出のしかた（音量の下見で決める）。</summary>
/// <param name="UseBlack">無音では分けられないので全尺を暗転で走査する。</param>
/// <param name="TrackIndex">無音の検出に使う音声トラック（0 始まり）。</param>
/// <param name="ThresholdDb">無音とみなす音量（補正後）。</param>
/// <param name="Reason">選んだ理由（ログ用）。</param>
public sealed record CutPlan(bool UseBlack, int TrackIndex, double ThresholdDb, string Reason);

/// <summary>
/// 録画設定（音量・雑音・ゲーム音の入るトラック）の違いを吸収するための音量の判断（PRC-02 ①の前段・NFR-12。純粋ロジック）。
/// <list type="bullet">
/// <item>中央値が最も大きいトラックを使う（OBS でゲーム音を 2 本目に録る設定・1 本目が無音の録画に対応）。</item>
/// <item>しきい値 = max(設定の値 + 音量の差（中央値 − 基準の中央値。±3dB 以内は 0、超えた分だけ）, 床 + 余裕)。標準の音量で雑音の無い録画では設定の値のまま。
/// 音量を下げた録画では同じだけ下げ、雑音が乗る録画では床の少し上に上げる。</item>
/// <item>音声が無い・無音と試合中を音量で分けられない（中央値 − 床が小さい）ときは、全尺を暗転で走査する。</item>
/// </list>
/// </summary>
public static partial class AudioLevelRules
{
    /// <summary>音量の下見の窓（サンプル数）。48kHz で 2400 サンプル＝50ms。</summary>
    public const int WindowSamples = 2400;

    /// <summary>音量の下見の窓の長さ（秒）。</summary>
    public const double WindowSeconds = WindowSamples / 48000.0;

    /// <summary>しきい値の基準にする試合中の音量（50ms ごとの最大振幅）の中央値（実録画の実測 -19.3dB）。</summary>
    public const double ReferenceMedianDb = -19;

    /// <summary>音量の差がこれ以内なら、しきい値を補正しない（録画ごとの音量の小さな揺れで、利用者が調整したしきい値を動かさない）。</summary>
    public const double VolumeDeadBandDb = 3;

    /// <summary>しきい値を床からこれだけ上に置く（雑音の山の上下動を吸収。-60dBFS の雑音で無音中の山は床 +3.6dB まで）。</summary>
    public const double FloorMarginDb = 6;

    /// <summary>
    /// 中央値 − 床がこれ未満なら無音では分けられない（雑音の山が試合中の静かな場面と重なる）。
    /// 実測: 標準 71dB・-60dBFS の雑音 43dB・-50dBFS の雑音 33dB（重なる）。
    /// </summary>
    public const double MinSeparationDb = 38;

    /// <summary>中央値がこれ未満のトラックは無音（使わない）。</summary>
    public const double SilentTrackDb = -90;

    /// <summary>無音で分けた区間がこれを超えたら、切れ目を取りこぼしたとみなして全尺の暗転走査に切り替える（秒）。</summary>
    public const double MaxSegmentSeconds = 600;

    /// <summary>全尺を暗転で走査するときの最短継続（秒）。試合中の 0.1 秒ほどの暗い閃光で試合を割らない。</summary>
    public const double FullScanMinBlackSeconds = 0.3;

    private const double MinLevelDb = -120;

    /// <summary>音量の列（dB）から中央値と床を求める。空なら null。</summary>
    public static AudioLevelProfile? Profile(IReadOnlyList<double> levelsDb)
    {
        if (levelsDb.Count == 0)
        {
            return null;
        }

        var sorted = levelsDb.Select(v => double.IsFinite(v) ? Math.Max(v, MinLevelDb) : MinLevelDb).Order().ToArray();
        return new AudioLevelProfile(Percentile(sorted, 0.5), Percentile(sorted, 0.005));
    }

    /// <summary>トラックごとの音量の様子と設定のしきい値から、切れ目の検出のしかたを決める。</summary>
    public static CutPlan Plan(IReadOnlyList<AudioLevelProfile?> tracks, double userThresholdDb)
    {
        var best = tracks
            .Select((p, i) => (Profile: p, Index: i))
            .Where(t => t.Profile is not null && t.Profile.MedianDb >= SilentTrackDb)
            .OrderByDescending(t => t.Profile!.MedianDb)
            .FirstOrDefault();
        if (best.Profile is null)
        {
            return new CutPlan(true, 0, userThresholdDb, "音声なし");
        }

        var p = best.Profile;
        var difference = p.MedianDb - ReferenceMedianDb;
        var shift = Math.Sign(difference) * Math.Max(0, Math.Abs(difference) - VolumeDeadBandDb);
        var threshold = Math.Max(userThresholdDb + shift, p.FloorDb + FloorMarginDb);
        var inv = CultureInfo.InvariantCulture;
        var detail = string.Create(inv, $"track={best.Index} median={p.MedianDb:F1}dB floor={p.FloorDb:F1}dB threshold={threshold:F1}dB");
        return p.SeparationDb < MinSeparationDb
            ? new CutPlan(true, best.Index, threshold, $"無音と試合中を音量で分けられない（{detail}）")
            : new CutPlan(false, best.Index, threshold, detail);
    }

    /// <summary>切れ目で分けた区間に、長すぎる（切れ目を取りこぼした疑いのある）ものがあるか。</summary>
    public static bool HasOverlongSegment(IReadOnlyList<double> cutSeconds, double durationSeconds)
    {
        var bounds = cutSeconds.Where(c => c > 0 && c < durationSeconds).Order().Prepend(0).Append(durationSeconds).ToList();
        return bounds.Zip(bounds.Skip(1)).Any(p => p.Second - p.First > MaxSegmentSeconds);
    }

    /// <summary>全尺を暗転で走査するときの最短継続（設定の値がこれより短くてもこの値）。</summary>
    public static double FullScanMinBlack(double blackMinSeconds) => Math.Max(blackMinSeconds, FullScanMinBlackSeconds);

    /// <summary>
    /// FFmpeg の <c>astats</c>＋<c>ametadata=print</c> の出力を 1 行ずつ読み、窓ごとの開始時刻と最大振幅（dB）にする。
    /// 音が全く無い窓（-inf）は最小値にする。
    /// </summary>
    public sealed class TimedLevelReader
    {
        private readonly List<TimedLevel> _levels = [];
        private double _time;

        /// <summary>読んだ窓（時刻順）。</summary>
        public IReadOnlyList<TimedLevel> Levels => _levels;

        /// <summary>最後に読んだ窓の時刻（進み具合の表示用）。</summary>
        public double LastTimeSec => _time;

        /// <summary>出力の 1 行を読む（「frame:… pts_time:12.3」の行で時刻を、「…Peak_level=-18.7」の行で音量を取る）。</summary>
        public void Add(string line)
        {
            if (TimeLine().Match(line) is { Success: true } t)
            {
                _time = double.TryParse(t.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : _time;
            }
            else if (LevelLine().Match(line) is { Success: true } m)
            {
                _levels.Add(new TimedLevel(_time,
                    double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
                        ? Math.Max(v, MinLevelDb)
                        : MinLevelDb));
            }
        }
    }

    /// <summary>出力全体を読む（テスト・調査用）。</summary>
    public static IReadOnlyList<TimedLevel> ParseTimedLevels(string output)
    {
        var reader = new TimedLevelReader();
        foreach (var line in output.Split('\n'))
        {
            reader.Add(line);
        }

        return reader.Levels;
    }

    private static double Percentile(double[] sorted, double p) => sorted[Math.Clamp((int)(sorted.Length * p), 0, sorted.Length - 1)];

    [GeneratedRegex(@"Peak_level=(\S+)")]
    private static partial Regex LevelLine();

    [GeneratedRegex(@"pts_time:(\S+)")]
    private static partial Regex TimeLine();
}
