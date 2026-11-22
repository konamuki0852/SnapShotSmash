namespace SmashSnapShot.Wpf.ViewModels;

/// <summary>お気に入りの星の表示（FN-30。試合カードとショートタイルで共通）。純粋ロジック。</summary>
public static class FavoriteDisplay
{
    /// <summary>星（☆＝お気に入りでない／★＝お気に入り）。</summary>
    public static string Glyph(bool favorite) => favorite ? "★" : "☆";

    /// <summary>星を押したときに起きること（読み上げ・ツールチップ）。</summary>
    public static string ActionText(bool favorite) => favorite ? "お気に入りから外す" : "お気に入りに登録";
}
