namespace SmashSnapShot.Wpf.Models;

/// <summary>試合情報の値をどう得たか（試合 DB の *_source 列）。</summary>
public enum InfoSource
{
    /// <summary>映像から自動で判定した。</summary>
    Auto,

    /// <summary>利用者が手で直した。</summary>
    Manual,

    /// <summary>ファイル名から読んだ（v1.x 取り込み・再構築）。</summary>
    FileName,
}

/// <summary>
/// 試合情報（勝敗・世界戦闘力・自分/相手キャラ・総合世界戦闘力）と、それぞれの出所。未判定は null。
/// 世界戦闘力（<see cref="Gsp"/>）はその試合の自分キャラの値、総合世界戦闘力（<see cref="TotalGsp"/>）はキャラによらない値
/// （出所は <see cref="GspSource"/> に従う。手修正の対象外）。
/// </summary>
public sealed record MatchInfo(
    MatchOutcome? Outcome = null,
    InfoSource? OutcomeSource = null,
    long? Gsp = null,
    InfoSource? GspSource = null,
    string? MyFighter = null,
    string? OpponentFighter = null,
    InfoSource? FighterSource = null,
    long? TotalGsp = null)
{
    /// <summary>何も判定されていない試合情報。</summary>
    public static MatchInfo Empty { get; } = new();
}

/// <summary>保存する試合の元の録画（ENT-09 の登録内容）。</summary>
public sealed record RecordingEntry(
    string? Path,
    string Name,
    DateTime RecordedAt,
    RecordingDateSource RecordedAtSource,
    double? DurationSec = null,
    long? SizeBytes = null,
    DateTime? FileModifiedAt = null);

/// <summary>保存する試合（ENT-10 の登録内容）。</summary>
public sealed record MatchEntry(
    int MatchNo,
    double? StartSec,
    double? EndSec,
    double? DurationSec,
    DateTime PlayedAt,
    string ClipPath,
    string? ThumbPath,
    MatchInfo Info,
    bool Shorted = false);

/// <summary>試合 DB から読んだ試合（録画名・録画日時を結合済み）。</summary>
public sealed record MatchRecord(
    long Id,
    long RecordingId,
    string RecordingName,
    string? RecordingPath,
    DateTime RecordedAt,
    int MatchNo,
    double? StartSec,
    double? EndSec,
    double? DurationSec,
    DateTime PlayedAt,
    string ClipPath,
    string? ThumbPath,
    MatchInfo Info,
    bool Shorted,
    DateTime UpdatedAt,
    bool Favorite = false);

/// <summary>試合 DB から読んだショート（元の試合の情報を結合済み。ライブラリ外・v1.x のショートは元の試合が無い）。</summary>
public sealed record ShortRecord(
    long Id,
    long? MatchId,
    string Path,
    string? ThumbPath,
    bool Uploaded,
    DateTime? UploadedAt,
    string? VideoUrl,
    DateTime CreatedAt,
    string? OpponentFighter,
    MatchOutcome? Outcome,
    bool Favorite = false);

/// <summary>試合を保存した録画の要約（SCR-14 の「最近の取り込み」の保存済みの行）。</summary>
public sealed record RecentRecording(
    long Id,
    string? Path,
    string Name,
    long? SizeBytes,
    double? DurationSec,
    DateTime SavedAt,
    int Matches,
    int Wins,
    int Losses);

/// <summary>試合 DB にある録画（同じ録画の取り込み直しを見分ける）。</summary>
public sealed record StoredRecording(long Id, DateTime? FileModifiedAt);

/// <summary>分割の記録の出所（ENT-13 の source）。</summary>
public enum SplitSource
{
    /// <summary>確認画面から保存した。</summary>
    Manual,

    /// <summary>自動分割で分割した（FN-31）。</summary>
    Scheduled,
}

/// <summary>分割の記録 1 件（ENT-13）。<see cref="FileModifiedAt"/> は分割したときの録画の最終更新日時（秒まで）。</summary>
public sealed record SplitRecord(string Path, DateTime FileModifiedAt);

/// <summary>試合一覧の勝敗の絞り込み。</summary>
public enum OutcomeFilter
{
    All,
    Win,
    Lose,

    /// <summary>判定不可と未判定。</summary>
    Unknown,
}

/// <summary>試合一覧のショート化の絞り込み。</summary>
public enum ShortFilter
{
    All,
    Made,
    NotMade,
}

/// <summary>試合一覧の並べ替え。</summary>
public enum MatchSort
{
    NewestFirst,
    OldestFirst,
    GspHighFirst,
    GspLowFirst,
}

/// <summary>試合一覧の条件（SCR-16 の検索・絞り込み・並べ替え）。期間は [From, To)。</summary>
public sealed record MatchQuery
{
    public DateTime? From { get; init; }

    public DateTime? To { get; init; }

    public OutcomeFilter Outcome { get; init; } = OutcomeFilter.All;

    /// <summary>相手キャラ（正式名）。null または空なら指定なし。</summary>
    public IReadOnlyCollection<string>? Opponents { get; init; }

    public ShortFilter Short { get; init; } = ShortFilter.All;

    /// <summary>相手キャラ・自分キャラ・録画名・日付（例 10/10）の部分一致。</summary>
    public string? Search { get; init; }

    /// <summary>特定の録画の試合だけ（取り込み画面の「ライブラリで見る」）。</summary>
    public long? RecordingId { get; init; }

    /// <summary>お気に入りの試合だけ（SCR-16-I22）。</summary>
    public bool FavoritesOnly { get; init; }

    public MatchSort Sort { get; init; } = MatchSort.NewestFirst;
}

/// <summary>ショート一覧の投稿状態の絞り込み。</summary>
public enum UploadFilter
{
    All,
    NotUploaded,
    Uploaded,
}
