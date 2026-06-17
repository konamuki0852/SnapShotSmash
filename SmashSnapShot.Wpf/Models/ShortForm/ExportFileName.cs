namespace SmashSnapShot.Wpf.Models.ShortForm;

/// <summary>
/// ショート動画の既定の書き出しファイル名を組み立てる純粋ロジック。
/// 「元ファイル名 + プラットフォーム略称(YouTube→Y / X→X) + ツイート用タグ」を `_` 連結する。
/// ＃と空白は Windows で有効な文字なのでそのまま残し、ファイル名禁止文字のみ除去・120文字上限。
/// </summary>
public static class ExportFileName
{
    /// <summary>拡張子なしの元ファイル名・プリセット・タグから出力ファイル名（.mp4付き）を作る。</summary>
    public static string Build(string? originalNameNoExt, ShortFormPreset preset, string? tags)
    {
        var orig = originalNameNoExt ?? "";
        var platform = preset == ShortFormPreset.YouTubeShorts ? "Y" : "X";
        var tag = (tags ?? "").Trim(); // ＃・空白はそのまま

        var combined = string.Join("_",
            new[] { orig, platform, tag }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var safe = Sanitize(combined);
        if (safe.Length > 120) safe = safe[..120]; // 長すぎ防止
        return safe + ".mp4";
    }

    /// <summary>ファイル名に使えない文字だけ除去（＃・空白は有効なので残す）。空になれば "short"。</summary>
    public static string Sanitize(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Where(c => !invalid.Contains(c)).ToArray()).Trim();
        return cleaned.Length == 0 ? "short" : cleaned;
    }
}
