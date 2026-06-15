namespace SmashSnapShot.Wpf.Services;

/// <summary>
/// VS画面のキャラ名（英語/ローマ字）を日本語のファイター名へ変換する。
/// 表が未収載・プレイヤー名等で一致しない場合は元の文字列をそのまま返す。
/// </summary>
public static class FighterNames
{
    // キー: 英大文字・空白除去で正規化したVS画面表記 → 値: 日本語ファイター名
    private static readonly Dictionary<string, string> _defaults = new()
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

    /// <summary>組み込みの既定マップ（読み取り専用）</summary>
    public static IReadOnlyDictionary<string, string> Defaults => _defaults;

    // 既定 + ユーザー変更 をマージした実効マップ（変更時に再構築）
    private static Dictionary<string, string>? _effective;

    private static Dictionary<string, string> Effective
    {
        get
        {
            if (_effective is null) Rebuild();
            return _effective!;
        }
    }

    /// <summary>キーを正規化（英数字のみ・大文字）。</summary>
    public static string Normalize(string? s) =>
        string.IsNullOrEmpty(s) ? "" : new string(s.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static void Rebuild()
    {
        var map = new Dictionary<string, string>(_defaults);
        var ov = AppSettings.Instance.FighterNameOverrides;
        if (ov is not null)
        {
            foreach (var kv in ov)
            {
                var key = Normalize(kv.Key);
                if (key.Length == 0) continue;
                if (string.IsNullOrWhiteSpace(kv.Value)) map.Remove(key); // 空値=既定の削除
                else map[key] = kv.Value.Trim();
            }
        }
        _effective = map;
    }

    /// <summary>マップ変更後に再構築させる。</summary>
    public static void Invalidate() => _effective = null;

    /// <summary>現在有効なマップ（編集UI表示用、キー昇順）。</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> GetEffectiveEntries() =>
        Effective.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();

    /// <summary>
    /// 編集後の (キー→日本語名) 一覧を受け取り、既定との差分を overrides として保存する。
    /// 既定から消された項目は空値マーカーで残し、削除を表現する。
    /// </summary>
    public static void SaveEdited(IEnumerable<KeyValuePair<string, string>> edited)
    {
        var editedMap = new Dictionary<string, string>();
        foreach (var kv in edited)
        {
            var key = Normalize(kv.Key);
            if (key.Length == 0 || string.IsNullOrWhiteSpace(kv.Value)) continue;
            editedMap[key] = kv.Value.Trim(); // 重複キーは後勝ち
        }

        var overrides = new Dictionary<string, string>();
        // 追加・変更（既定と異なるものだけ記録）
        foreach (var kv in editedMap)
            if (!_defaults.TryGetValue(kv.Key, out var def) || def != kv.Value)
                overrides[kv.Key] = kv.Value;
        // 既定から削除されたもの → 空値マーカー
        foreach (var key in _defaults.Keys)
            if (!editedMap.ContainsKey(key))
                overrides[key] = "";

        AppSettings.Instance.FighterNameOverrides = overrides.Count > 0 ? overrides : null;
        AppSettings.Instance.Save();
        Invalidate();
    }

    public static string? ToJapanese(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        var key = Normalize(name);
        return Effective.TryGetValue(key, out var jp) ? jp : name;
    }
}
