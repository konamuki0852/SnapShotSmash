namespace SmashSnapShot.Wpf.Services.YouTube;

/// <summary>YouTube 連携のエラー種別（利用者向けメッセージ ERR-08〜10 に対応）。</summary>
public enum YouTubeErrorKind
{
    /// <summary>認証・権限（設定なし・認可拒否・401/403 権限） → ERR-08</summary>
    Auth,

    /// <summary>クォータ超過（403 quotaExceeded・429） → ERR-09</summary>
    Quota,

    /// <summary>サーバ/ネットワーク（5xx・接続失敗） → ERR-10</summary>
    Server,

    Other,
}

/// <summary>YouTube API 連携で発生したエラー。<see cref="Kind"/> で利用者向け文言に整形する。</summary>
public sealed class YouTubeApiException(YouTubeErrorKind kind, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public YouTubeErrorKind Kind { get; } = kind;
}
