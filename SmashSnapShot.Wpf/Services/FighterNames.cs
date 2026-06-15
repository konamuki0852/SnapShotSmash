namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// VS画面のキャラ名（英語/ローマ字）を日本語のファイター名へ変換する。
/// 表が未収載・プレイヤー名等で一致しない場合は元の文字列をそのまま返す。
/// </summary>
public static class FighterNames
{
    // キー: 英大文字・空白除去で正規化したVS画面表記 → 値: 日本語ファイター名
    private static readonly Dictionary<string, string> Map = new()
    {
        ["MARIO"] = "マリオ",
        ["DONKEYKONG"] = "ドンキーコング", ["DK"] = "ドンキーコング",
        ["LINK"] = "リンク",
        ["SAMUS"] = "サムス", ["DARKSAMUS"] = "ダークサムス",
        ["YOSHI"] = "ヨッシー",
        ["KIRBY"] = "カービィ",
        ["FOX"] = "フォックス",
        ["PIKACHU"] = "ピカチュウ",
        ["LUIGI"] = "ルイージ",
        ["NESS"] = "ネス",
        ["CAPTAINFALCON"] = "キャプテン・ファルコン", ["FALCON"] = "キャプテン・ファルコン",
        ["JIGGLYPUFF"] = "プリン", ["PURIN"] = "プリン",
        ["PEACH"] = "ピーチ", ["DAISY"] = "デイジー",
        ["BOWSER"] = "クッパ", ["KOOPA"] = "クッパ",
        ["ICECLIMBERS"] = "アイスクライマー",
        ["SHEIK"] = "シーク",
        ["ZELDA"] = "ゼルダ",
        ["DRMARIO"] = "ドクターマリオ",
        ["PICHU"] = "ピチュー",
        ["FALCO"] = "ファルコ",
        ["MARTH"] = "マルス", ["LUCINA"] = "ルキナ",
        ["YOUNGLINK"] = "こどもリンク",
        ["GANONDORF"] = "ガノンドロフ", ["GANON"] = "ガノンドロフ",
        ["MEWTWO"] = "ミュウツー",
        ["ROY"] = "ロイ", ["CHROM"] = "クロム",
        ["MRGAMEWATCH"] = "Mr.ゲーム＆ウォッチ", ["GAMEWATCH"] = "Mr.ゲーム＆ウォッチ",
        ["METAKNIGHT"] = "メタナイト",
        ["PIT"] = "ピット", ["DARKPIT"] = "ブラックピット",
        ["ZEROSUITSAMUS"] = "ゼロスーツサムス", ["ZSS"] = "ゼロスーツサムス",
        ["WARIO"] = "ワリオ",
        ["SNAKE"] = "スネーク",
        ["IKE"] = "アイク",
        ["POKEMONTRAINER"] = "ポケモントレーナー",
        ["DIDDYKONG"] = "ディディーコング", ["DIDDY"] = "ディディーコング",
        ["LUCAS"] = "リュカ",
        ["SONIC"] = "ソニック",
        ["KINGDEDEDE"] = "デデデ", ["DEDEDE"] = "デデデ",
        ["OLIMAR"] = "ピクミン＆オリマー",
        ["LUCARIO"] = "ルカリオ",
        ["ROB"] = "ロボット",
        ["TOONLINK"] = "トゥーンリンク",
        ["WOLF"] = "ウルフ",
        ["VILLAGER"] = "むらびと",
        ["MEGAMAN"] = "ロックマン",
        ["WIIFITTRAINER"] = "Wii Fit トレーナー",
        ["ROSALINA"] = "ロゼッタ＆チコ", ["ROSALINALUMA"] = "ロゼッタ＆チコ",
        ["LITTLEMAC"] = "リトル・マック",
        ["GRENINJA"] = "ゲッコウガ",
        ["MIIBRAWLER"] = "格闘Mii", ["MIISWORDFIGHTER"] = "剣術Mii", ["MIIGUNNER"] = "射撃Mii",
        ["PALUTENA"] = "パルテナ",
        ["PACMAN"] = "パックマン",
        ["ROBIN"] = "ルフレ",
        ["SHULK"] = "シュルク",
        ["BOWSERJR"] = "クッパJr.",
        ["DUCKHUNT"] = "ダックハント",
        ["RYU"] = "リュウ", ["KEN"] = "ケン",
        ["CLOUD"] = "クラウド",
        ["CORRIN"] = "カムイ",
        ["BAYONETTA"] = "ベヨネッタ",
        ["INKLING"] = "インクリング",
        ["RIDLEY"] = "リドリー",
        ["SIMON"] = "シモン", ["RICHTER"] = "リヒター",
        ["KINGKROOL"] = "キングクルール", ["KROOL"] = "キングクルール",
        ["ISABELLE"] = "しずえ",
        ["INCINEROAR"] = "ガオガエン",
        ["PIRANHAPLANT"] = "パックンフラワー",
        ["JOKER"] = "ジョーカー",
        ["HERO"] = "勇者",
        ["BANJOKAZOOIE"] = "バンジョー＆カズーイ", ["BANJO"] = "バンジョー＆カズーイ",
        ["TERRY"] = "テリー",
        ["BYLETH"] = "ベレト", // ベレス含む
        ["MINMIN"] = "ミェンミェン", ["MINMINN"] = "ミェンミェン",
        ["STEVE"] = "スティーブ", ["ALEX"] = "アレックス",
        ["ZOMBIE"] = "ゾンビ", ["ENDERMAN"] = "エンダーマン",
        ["SEPHIROTH"] = "セフィロス",
        ["PYRA"] = "ホムラ", ["MYTHRA"] = "ヒカリ", ["PYRAMYTHRA"] = "ホムラ／ヒカリ",
        ["KAZUYA"] = "カズヤ",
        ["SORA"] = "ソラ",
    };

    public static string? ToJapanese(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        var key = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return Map.TryGetValue(key, out var jp) ? jp : name;
    }
}
