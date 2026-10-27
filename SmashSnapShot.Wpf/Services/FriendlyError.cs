namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// 例外メッセージ（生のFFmpeg出力を含む）を、一般ユーザー向けの
/// 「要約・対処ヒント・技術詳細」に整形する。
/// </summary>
public static class FriendlyError
{
    public static (string Summary, string Hint, string Detail) Describe(Exception ex)
    {
        var raw = ex.Message ?? "";
        var lower = raw.ToLowerInvariant();

        // YouTube 連携エラー（ERR-08〜10）。種別で分類済みなのでそれに従う。
        if (ex is YouTube.YouTubeApiException yt)
            return yt.Kind switch
            {
                YouTube.YouTubeErrorKind.Auth => ("YouTube の認証に失敗しました。",
                    "Google Cloud で作成した OAuth クライアント設定を配置し、認可し直してください（アップロード権限の許可が必要です）。", raw),
                YouTube.YouTubeErrorKind.Quota => ("YouTube のアップロード上限に達した可能性があります。",
                    "時間をおいて再試行してください（無料枠は 1 日あたり約 6 本です）。", raw),
                YouTube.YouTubeErrorKind.Server => ("YouTube への通信に失敗しました。",
                    "ネットワークを確認し、時間をおいて再試行してください。", raw),
                _ => ("YouTube への操作に失敗しました。",
                    "時間をおいて再試行してください。詳しくは下の技術情報をご確認ください。", raw),
            };

        // 試合データ（DB）の読み書きの失敗（ERR-12）。版が新しすぎる場合も含む。
        if (ex is System.Data.Common.DbException)
            return ("試合データを読み書きできませんでした。",
                    "アプリを再起動してください。直らない場合は「設定 › FFmpeg・その他 › 試合データを再構築」で、保存した試合ファイルから作り直せます（手で直したキャラ名は失われます）。", raw);

        // 保存先（保存ルート）が使えない（ERR-13）
        if (ex is Models.SaveRootUnavailableException)
            return ("試合の保存先に書き込めません。",
                    "「設定 › 保存先と命名」で書き込みできるフォルダを選んでください（外付けドライブなら接続を確認してください）。", raw);

        // 保存先に同名のファイル（ERR-14）
        if (ex is Models.FileNameConflictException conflict)
            return ($"保存先に同じ名前のファイルが {conflict.Paths.Count} 件あります。",
                    "「上書きする」「別の名前で保存する（末尾に番号）」「その試合を保存しない」から選んでください。", raw);

        // 試合ファイルの改名の失敗（ERR-11）
        if (ex is Models.MatchFileRenameException)
            return ("ファイル名を変更できませんでした。試合情報は変更していません。",
                    "同名のファイルが無いか、動画を再生中（他アプリで使用中）でないか確認して、もう一度お試しください。", raw);

        // FFmpegを起動できない（未導入・パス不正）
        if (ex is System.ComponentModel.Win32Exception
            || lower.Contains("起動に失敗") || lower.Contains("cannot find") || lower.Contains("no such file"))
            return ("FFmpeg を起動できませんでした。",
                    "初回ガイドまたは「設定 › FFmpeg・その他」の案内に従って ffmpeg.exe / ffprobe.exe を置き、「もう一度確認」を押してください。", raw);

        // 読み込めない/壊れた動画
        if (lower.Contains("動画として読み込め") || lower.Contains("invalid data")
            || lower.Contains("could not find codec") || lower.Contains("moov atom not found"))
            return ("この動画ファイルを読み込めませんでした。",
                    "ファイルが壊れていないか、対応形式（mp4 / mov / mkv 等）か確認してください。別のファイルでも試せます。", raw);

        // ディスク容量不足
        if (lower.Contains("no space") || lower.Contains("空き容量") || lower.Contains("disk full")
            || lower.Contains("not enough space") || lower.Contains("stream was too long"))
            return ("ディスクの空き容量が不足している可能性があります。",
                    "保存先（保存ルート）のドライブと一時フォルダ（%TEMP%）の空きを確保してください。", raw);

        // タイムアウト
        if (lower.Contains("タイムアウト") || lower.Contains("完了しなかった"))
            return ("処理が時間内に終わらず中断しました。",
                    "ファイルが非常に長い／重い可能性があります。短いファイルで試すか、時間をおいて再実行してください。", raw);

        // ショート書き出しの失敗
        if (lower.Contains("書き出し") || lower.Contains("オーバーレイ"))
            return ("動画の書き出しに失敗しました。",
                    "設定やファイルを確認してもう一度お試しください。スタジオの「⑤ 書き出し」で GPU のオン/オフを切り替えると改善する場合があります。", raw);

        // FFmpeg一般エラー
        if (lower.Contains("ffmpeg"))
            return ("動画の処理に失敗しました。",
                    "ファイルが壊れている可能性があります。別のファイルでお試しください。詳しくは下の技術情報をご確認ください。", raw);

        // その他
        return ("予期しないエラーが発生しました。",
                "もう一度お試しください。繰り返す場合は下の技術情報をご確認ください。", raw);
    }
}
