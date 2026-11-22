using System.IO;
using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 録画・試合ファイルから世界戦闘力（GSP。自分キャラの値）と総合世界戦闘力を読み取る（PRC-13）。
/// 試合の冒頭付近に写る「READY to FIGHT」画面を冒頭密サンプリングで探し、
/// 固定領域 OCR（<see cref="GspOcrService"/>）で数値を読む。ファイル名への反映は呼び出し側（PRC-17）が行う。
/// </summary>
public class GspExtractionService
{
    // 「READY to FIGHT」画面（世界戦闘力）は短い（数フレーム〜数秒）ことがあり、クリップ冒頭に出る。
    // 取りこぼさないよう冒頭は密（0.5s間隔・12sまで）、以降は保険として粗（2s間隔・30sまで）に走査する。
    private const double SampleStartSeconds = 0.5;
    private const double DenseStepSeconds = 0.5;
    private const double DenseUntilSeconds = 12.0;
    private const double CoarseStepSeconds = 2.0;
    private const double SampleMaxSeconds = 30.0;
    // 区間の走査で、値を確定した後に値の読めないサンプルがこれだけ続いたら、世界戦闘力の出る画面を抜けたとみなして止める。
    private const int RangeStopAfterMisses = 4;

    /// <summary>走査するサンプル時刻（秒）。冒頭は密、以降は粗。</summary>
    private static IEnumerable<double> SampleTimes(double end)
    {
        for (var t = SampleStartSeconds; t <= Math.Min(DenseUntilSeconds, end); t += DenseStepSeconds)
        {
            yield return t;
        }

        for (var t = DenseUntilSeconds + CoarseStepSeconds; t <= end; t += CoarseStepSeconds)
        {
            yield return t;
        }
    }

    private readonly VideoCutterService _cutter = new();
    private readonly GspOcrService _ocr = new();

    /// <summary>
    /// クリップ冒頭を密（以降は粗）にサンプリングしてフレームを取り出し領域 OCR して、世界戦闘力と総合世界戦闘力をそれぞれ確定する。
    /// 2 フレームで同値が得られたら確定（1 桁誤読の対策）し、両方が確定したら走査を止める。単発候補のみなら
    /// （書式＋領域＋ラベルの三重検証済みのため）その値を採用。異なる値の混在は曖昧として不採用。
    /// </summary>
    public async Task<GspValues> DetectGspAsync(string videoPath, CancellationToken ct = default)
    {
        var duration = await _cutter.GetDurationAsync(videoPath, ct);
        var end = duration > 0 ? Math.Min(SampleMaxSeconds, duration) : SampleMaxSeconds;
        var gsp = new FirstConfirmed();
        var total = new FirstConfirmed();
        foreach (var at in SampleTimes(end))
        {
            if (await ReadFrameAsync(videoPath, at, "Gsp.Frame", ct) is { } read)
            {
                gsp.Add(read.Gsp);
                total.Add(read.Total);
                if (gsp.Confirmed is not null && total.Confirmed is not null)
                {
                    break;
                }
            }
        }

        return new GspValues(gsp.Result, total.Result);
    }

    /// <summary>
    /// 元動画の指定区間 [startSec, endSec] を密（0.5s間隔）にサンプリングして世界戦闘力と総合世界戦闘力を検出する。
    /// 分割時に「試合判定されていないシーン（＝キャラ選択/READY to FIGHT が写る短い区間）」から
    /// 世界戦闘力を拾うために使う。読めなかった方は null。
    /// キャラ選択画面ではカーソルが乗ったキャラの値が出るため、最初に確定した値では止めず、値の読める画面が続く間は
    /// 読み続けて最後に確定した値（＝最後に選んだキャラの値）を採る。カーソルが通り過ぎた別キャラの値を採らないため。
    /// </summary>
    public async Task<GspValues> DetectGspInRangeAsync(string videoPath, double startSec, double endSec, CancellationToken ct = default)
    {
        var gsp = new LastConfirmed();
        var total = new LastConfirmed();
        var misses = 0;
        for (var at = Math.Max(0, startSec); at <= endSec; at += DenseStepSeconds)
        {
            var read = await ReadFrameAsync(videoPath, at, "Gsp.Range", ct);
            if (read is { } r && (r.Gsp is not null || r.Total is not null))
            {
                misses = 0;
                gsp.Add(r.Gsp);
                total.Add(r.Total);
            }
            else if ((gsp.Confirmed is not null || total.Confirmed is not null) && ++misses >= RangeStopAfterMisses)
            {
                break;
            }
        }

        return new GspValues(gsp.Result, total.Result);
    }

    /// <summary>1 フレームを取り出して読む。フレームの取り出し・読み取りに失敗したら null（ログに残して次へ）。</summary>
    private async Task<GspValues?> ReadFrameAsync(string videoPath, double at, string logLabel, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        // OCR（BitmapDecoder）がフレーム画像を開いている間に次の ffmpeg 抽出が同じファイルを
        // 上書きしようとすると、ファイルロックで「Error muxing a packet」になり抽出が失敗する。
        // それを避けるため、サンプルごとに別ファイルに取り出して都度削除する。
        var frameDir = AppPaths.EnsureGspTempDir();
        var framePath = Path.Combine(frameDir, $"{Guid.NewGuid():N}.jpg");
        try
        {
            // 元解像度（width<=0）で取り出す＝数字 1 文字あたりの画素を確保
            await _cutter.ExtractFrameAsync(videoPath, at, framePath, width: 0, ct);
            var (values, _) = await _ocr.ReadAsync(framePath, frameDir);
            return values;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 個別フレームの失敗（末尾超え・デコード不可等）は次のサンプルへ
            AppLog.Warn(logLabel, $"{Path.GetFileName(videoPath)} at={at:F1}s: {ex.Message}");
            return null;
        }
        finally
        {
            try { File.Delete(framePath); } catch { /* 一時ファイルの削除失敗は無視 */ }
        }
    }

    /// <summary>最初に 2 回読めた値で確定する（ファイルモード）。確定しなければ、候補が 1 種類だけのときその値。</summary>
    private sealed class FirstConfirmed
    {
        private readonly List<long> _candidates = [];

        public long? Confirmed { get; private set; }

        public long? Result => Confirmed ?? (_candidates.Distinct().Count() == 1 ? _candidates[0] : null);

        public void Add(long? value)
        {
            if (Confirmed is not null || value is not long v)
            {
                return;
            }

            if (_candidates.Contains(v))
            {
                Confirmed = v;
            }

            _candidates.Add(v);
        }
    }

    /// <summary>2 回読めた値のうち最後のもので確定する（範囲モード）。確定しなければ、候補が 1 種類だけのときその値。</summary>
    private sealed class LastConfirmed
    {
        private readonly List<long> _candidates = [];

        public long? Confirmed { get; private set; }

        public long? Result => Confirmed ?? (_candidates.Distinct().Count() == 1 ? _candidates[0] : null);

        public void Add(long? value)
        {
            if (value is not long v)
            {
                return;
            }

            if (_candidates.Contains(v))
            {
                Confirmed = v; // 2 回読めた値で確定（後でより新しい値が確定すれば置き換える）
            }

            _candidates.Add(v);
        }
    }
}
