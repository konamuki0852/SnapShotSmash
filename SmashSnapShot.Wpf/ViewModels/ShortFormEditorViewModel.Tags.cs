using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.ViewModels;

// 対戦カードのOCRからキャラ名を推定してツイート用タグを生成する。
public partial class ShortFormEditorViewModel
{
    // ===== ツイート用タグ =====
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportFileNamePreview))]
    private string tweetTags = "#スマブラSP #(自キャラ) #(相手キャラ)";
    [ObservableProperty] private string tagStatus = "";

    // OCR用にVS画面付近を複数フレーム取り、左右それぞれ多数決で確定する（火の粉や一瞬のブレに強い）。
    //
    // フレーム抽出・前処理（2値化・モルフォロジ）・OCRはCPUを使う重い処理で、キャラ名の確定は
    // 最速でなくてよい（画面を開いた瞬間の応答性の方が重要）。そのため本体は Task.Run で別スレッドに
    // 逃がし、UIスレッドは即座に空ける。ViewModelのプロパティ（画面にバインド）はUIスレッド以外から
    // 更新するとWPFが例外を出すため、結果反映だけ RunOnUi 経由でUIスレッドへ戻す。
    private Task DetectFightersAsync()
    {
        RunOnUi(() => TagStatus = "キャラ名を推定しています...");
        return Task.Run(DetectFightersCoreAsync);
    }

    private async Task DetectFightersCoreAsync()
    {
        if (string.IsNullOrEmpty(FilePath) || !File.Exists(FilePath))
        {
            RunOnUi(() => TagStatus = "動画がありません。");
            return;
        }
        if (!OcrService.IsAvailable)
        {
            RunOnUi(() => TagStatus = "OCRが使えません。設定→時刻と言語→言語と地域→日本語→言語オプションで「OCR（光学式文字認識）」を追加してください。");
            return;
        }
        try
        {
            var frames = await ExtractOcrFramesAsync();
            if (frames.Count == 0)
            {
                RunOnUi(() => TagStatus = "OCR用のフレームを取得できませんでした。");
                return;
            }

            // 各フレームを個別にOCRし、左右ごとにトークン列を集める
            var lefts = new List<IReadOnlyList<string>>();
            var rights = new List<IReadOnlyList<string>>();
            string lastRaw = "";
            foreach (var frame in frames)
            {
                var (left, right, raw, _) = await _ocr.DetectFightersAsync(frame);
                lefts.Add(left);
                rights.Add(right);
                if (!string.IsNullOrWhiteSpace(raw)) lastRaw = raw;
            }

            var jl = FighterNames.Vote(lefts);
            var jr = FighterNames.Vote(rights);
            string Tag(string? n) => string.IsNullOrWhiteSpace(n) ? "(キャラ)" : n;

            RunOnUi(() =>
            {
                TweetTags = $"#スマブラSP #{Tag(jl)} #{Tag(jr)}";
                TagStatus = jl is null && jr is null
                    ? $"キャラ名を特定できませんでした（OCR例: {Trunc(lastRaw)}）。「OCR画像を確認」やキャラ名マップで調整できます。"
                    : $"推定: 1P={Tag(jl)} / 2P={Tag(jr)}";
            });
        }
        catch (Exception ex)
        {
            AppLog.Error("DetectFighters", ex);
            RunOnUi(() => TagStatus = $"推定に失敗: {ex.Message}");
        }
    }

    // ViewModelのバインド対象プロパティはUIスレッドから更新する（WPFのスレッド制約）。
    private static void RunOnUi(Action action)
    {
        var app = System.Windows.Application.Current;
        if (app is null || app.Dispatcher.CheckAccess()) action();
        else app.Dispatcher.Invoke(action);
    }

    // サムネに指定した時刻（VS画面が映る位置）を中心に、元解像度のフレームを数枚取り出す。
    private async Task<List<string>> ExtractOcrFramesAsync()
    {
        var dur = TotalDuration > 0 ? TotalDuration : await _cutter.GetDurationAsync(FilePath);
        var baseT = Math.Clamp(ThumbnailTime, 0, Math.Max(0, dur));
        var times = new[] { -1.0, -0.5, 0.0, 0.5, 1.0 }
            .Select(o => Math.Round(baseT + o, 2))
            .Where(t => t >= 0 && t <= dur)
            .Distinct()
            .ToList();
        if (times.Count == 0) times.Add(Math.Clamp(baseT, 0, Math.Max(0, dur)));

        var dir = Path.Combine(TempDir, "ocrframes");
        Directory.CreateDirectory(dir);

        var paths = new List<string>();
        for (int i = 0; i < times.Count; i++)
        {
            var path = Path.Combine(dir, $"f{i}.jpg");
            try
            {
                await _cutter.ExtractFrameAsync(FilePath, times[i], path, width: 0); // width<=0 ＝元解像度
                if (File.Exists(path)) paths.Add(path);
            }
            catch { /* 取得失敗フレームは捨てる */ }
        }
        return paths;
    }

    private static string Trunc(string s)
    {
        var oneLine = string.Join(" / ", (s ?? "").Split('\n', '\r').Select(t => t.Trim()).Where(t => t.Length > 0));
        return oneLine.Length > 120 ? oneLine[..120] + "…" : oneLine;
    }

    [RelayCommand]
    private async Task RedetectTags() => await DetectFightersAsync();

    /// <summary>
    /// OCRの前処理（名前バンドの元画像・白文字2値化後）を一時生成して、読み取った文字と確認用の画像一覧を返す。
    /// 前処理・OCR自体は重いため、DetectFightersAsync同様 Task.Run でUIスレッドを塞がないようにする。
    /// </summary>
    public Task<OcrCheckReport> BuildOcrDebugAsync() => Task.Run(BuildOcrDebugCoreAsync);

    private async Task<OcrCheckReport> BuildOcrDebugCoreAsync()
    {
        if (string.IsNullOrEmpty(FilePath) || !File.Exists(FilePath) || !OcrService.IsAvailable)
            return OcrCheckReport.Empty;

        var dur = TotalDuration > 0 ? TotalDuration : await _cutter.GetDurationAsync(FilePath);
        var baseT = Math.Clamp(ThumbnailTime, 0, Math.Max(0, dur));
        var dir = Path.Combine(TempDir, "ocrdebug");
        Directory.CreateDirectory(dir);
        var frame = Path.Combine(dir, "frame.jpg");
        try { await _cutter.ExtractFrameAsync(FilePath, baseT, frame, width: 0); }
        catch { return OcrCheckReport.Empty; }

        var (left, right, _, debug) = await _ocr.DetectFightersAsync(frame, dir);
        return new OcrCheckReport(left, right, debug);
    }

    [RelayCommand]
    private void CopyTags()
    {
        try { System.Windows.Clipboard.SetText(TweetTags ?? ""); ShowToast("タグをコピーしました"); } catch { }
    }
}
