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
        ["ICECLIMBERS"] = "アイスクライマー", ["ICECLIMBER"] = "アイスクライマー",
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
        ["PIT"] = "ピット", ["DARKPIT"] = "ブラックピット", ["BLACKPIT"] = "ブラックピット",
        ["ZEROSUITSAMUS"] = "ゼロスーツサムス", ["ZSS"] = "ゼロスーツサムス",
        ["WARIO"] = "ワリオ",
        ["SNAKE"] = "スネーク",
        ["IKE"] = "アイク",
        ["POKEMONTRAINER"] = "ポケモントレーナー",
        ["DIDDYKONG"] = "ディディーコング", ["DIDDY"] = "ディディーコング",
        ["LUCAS"] = "リュカ",
        ["SONIC"] = "ソニック",
        ["KINGDEDEDE"] = "デデデ", ["DEDEDE"] = "デデデ",
        ["OLIMAR"] = "ピクミン＆オリマー", ["PIKMINOLIMAR"] = "ピクミン＆オリマー",
        ["LUCARIO"] = "ルカリオ",
        ["ROB"] = "ロボット", ["ROBOT"] = "ロボット",
        ["TOONLINK"] = "トゥーンリンク",
        ["WOLF"] = "ウルフ",
        ["VILLAGER"] = "むらびと", ["MURABITO"] = "むらびと",
        ["MEGAMAN"] = "ロックマン", ["ROCKMAN"] = "ロックマン",
        ["WIIFITTRAINER"] = "Wii Fit トレーナー",
        ["ROSALINA"] = "ロゼッタ＆チコ", ["ROSALINALUMA"] = "ロゼッタ＆チコ", ["ROSETTACHIKO"] = "ロゼッタ＆チコ",
        ["LITTLEMAC"] = "リトル・マック",
        ["GRENINJA"] = "ゲッコウガ", ["GEKKOUGA"] = "ゲッコウガ",
        ["MIIBRAWLER"] = "格闘Mii", ["MIISWORDFIGHTER"] = "剣術Mii", ["MIIGUNNER"] = "射撃Mii",
        ["PALUTENA"] = "パルテナ",
        ["PACMAN"] = "パックマン",
        ["ROBIN"] = "ルフレ", ["REFLET"] = "ルフレ",
        ["SHULK"] = "シュルク",
        ["BOWSERJR"] = "クッパJr.", ["KOOPAJR"] = "クッパJr.",
        // クッパJr. のカラー違い（コクッパ）は VS 画面に本人の名前が出る（ROY はロイと区別できないので入れない）
        ["LARRY"] = "クッパJr.", ["MORTON"] = "クッパJr.", ["WENDY"] = "クッパJr.", ["IGGY"] = "クッパJr.",
        ["LEMMY"] = "クッパJr.", ["LUDWIG"] = "クッパJr.",
        ["DUCKHUNT"] = "ダックハント",
        ["RYU"] = "リュウ", ["KEN"] = "ケン",
        ["CLOUD"] = "クラウド",
        ["CORRIN"] = "カムイ", ["KAMUI"] = "カムイ",
        ["BAYONETTA"] = "ベヨネッタ",
        ["INKLING"] = "インクリング",
        ["RIDLEY"] = "リドリー",
        ["SIMON"] = "シモン", ["RICHTER"] = "リヒター",
        ["KINGKROOL"] = "キングクルール", ["KROOL"] = "キングクルール",
        ["ISABELLE"] = "しずえ", ["SHIZUE"] = "しずえ",
        ["INCINEROAR"] = "ガオガエン", ["GAOGAEN"] = "ガオガエン",
        ["PIRANHAPLANT"] = "パックンフラワー", ["PACKUNFLOWER"] = "パックンフラワー",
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
        ["HOMURAHIKARI"] = "ホムラ／ヒカリ", ["HIKARIHOMURA"] = "ホムラ／ヒカリ",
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

    /// <summary>
    /// キーを正規化（英数字のみ・大文字）。キャラ名に数字は無いため「0」は誤読のO（オー）として置換。
    /// 残りの数字はあいまい一致でワイルドカードとして扱う。
    /// </summary>
    public static string Normalize(string? s) =>
        string.IsNullOrEmpty(s) ? ""
        : new string(s.Where(char.IsLetterOrDigit).Select(c => c == '0' ? 'O' : char.ToUpperInvariant(c)).ToArray());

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

    // あいまい一致を採用する最小類似度（0..1）。これ未満は元の文字列を返す。
    private const double MatchThreshold = 0.6;
    // 名前の一部だけ読めたとき、読み落とした 1 文字あたりの距離。読み違い（1）より軽く数える。
    // 2 行の名前は文字が小さく斜体のため、行の端の文字や片方の行を丸ごと読み落としやすい（例: KING K. / ROOL → NG ROO）。
    private const double DropCost = 0.5;
    // 名前の一部とみなす最短の文字数（短い断片はどの名前にもありふれている）。あわせて名前の半分以上を読めていること。
    private const int MinFragmentLength = 4;

    public static string? ToJapanese(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return name;
        return ToJapaneseFromTokens(new[] { name }) ?? name; // 後方互換: 不一致なら元の文字列
    }

    /// <summary>
    /// 同じ側で読み取った複数語から最も近いキャラ名を選ぶ。
    /// 各語に加え、語の連結(例: DONKEY+KONG→DONKEYKONG、2 行の名前は上の行→下の行の順)も候補にする。
    /// （PIKMIN ＆ OLIMAR のように一部の語だけがキー[OLIMAR]の場合にも対応）
    /// 閾値以上の一致が無ければ null。
    /// </summary>
    public static string? ToJapaneseFromTokens(IEnumerable<string> tokens) => BestMatchFromTokens(tokens).Jp;

    /// <summary>
    /// <see cref="ToJapaneseFromTokens"/> と同じだが、一致スコア（0..1）も返す。複数フレーム投票の重み付けに使う。
    /// 閾値未満のときは Jp=null、Score は到達した最大値（診断用）。
    /// </summary>
    public static (string? Jp, double Score) BestMatchFromTokens(IEnumerable<string> tokens)
    {
        var toks = tokens.Select(Normalize).Where(t => t.Length > 0).ToList();
        if (toks.Count == 0) return (null, 0);

        // 連結（全部の語・2 行の名前は上の行→下の行）を先に見る。同点なら全部を使った方を採る
        // （DARK＋SAMUS は SAMUS 単独でもサムスに完全一致するが、正しいのは連結の DARKSAMUS）。
        var candidates = new List<string>();
        if (toks.Count > 1) candidates.Add(string.Concat(toks));
        candidates.AddRange(toks);

        string? best = null;
        double bestScore = 0;
        foreach (var cand in candidates)
        {
            var (jp, score) = MatchOne(cand);
            if (score > bestScore) { bestScore = score; best = jp; }
        }
        return (bestScore >= MatchThreshold ? best : null, bestScore);
    }

    /// <summary>
    /// 複数フレームのトークン列から、各フレームの最良一致をスコアで集計（重み付き投票）して
    /// 最も支持されたキャラ名を返す。どのフレームも閾値に達しなければ null。
    /// VS画面の数フレームを別々にOCRし、火の粉や一瞬のブレに強くするための採用ロジック。
    /// </summary>
    public static string? Vote(IEnumerable<IReadOnlyList<string>> frameTokens)
    {
        var tally = new Dictionary<string, double>();
        foreach (var tokens in frameTokens)
        {
            var (jp, score) = BestMatchFromTokens(tokens);
            if (jp is null) continue;
            tally[jp] = tally.GetValueOrDefault(jp) + score;
        }
        return tally.Count == 0 ? null : tally.OrderByDescending(kv => kv.Value).First().Key;
    }

    /// <summary>
    /// 1語に対する最良一致を返す。完全一致は1.0、それ以外はあいまい一致の類似度。
    /// 数字はOCRの誤読(=任意の文字)としてワイルドカード扱い。
    /// </summary>
    private static (string? Jp, double Score) MatchOne(string raw)
    {
        // 完全一致（読めなかった字＝数字を含む語は完全一致にしない。OO2 の数字を除いた OO が対応表の OO に一致していた）
        if (raw.All(char.IsLetter) && Effective.TryGetValue(raw, out var exact))
            return (exact, 1.0);

        // あいまい一致：レーベンシュタイン距離で最も近いキャラ名
        string? best = null;
        double bestScore = 0;
        foreach (var kv in Effective)
        {
            var score = Similarity(raw, kv.Key);
            if (score > bestScore) { bestScore = score; best = kv.Value; }
        }

        // 名前の一部だけ読めた（2 行の名前など）: 読み落としを読み違いより軽く数えた類似度でも比べる。
        // ただし 1 キャラだけに当てはまるときに限る（MII…ER は MIIGUNNER とも MIIBRAWLER とも取れる）。
        var parts = Effective.Where(kv => IsFragmentOf(raw, kv.Key)).ToList();
        if (parts.Count > 0 && parts.All(kv => kv.Value == parts[0].Value))
        {
            var score = parts.Max(kv => 1.0 - DropCost * (kv.Key.Length - raw.Length) / kv.Key.Length);
            if (score > bestScore) { bestScore = score; best = parts[0].Value; }
        }
        return (best, bestScore);
    }

    /// <summary>0..1 の類似度。OCR側の数字は任意の1文字に一致するワイルドカードとして扱う。</summary>
    private static double Similarity(string ocr, string key)
    {
        int max = Math.Max(ocr.Length, key.Length);
        return max == 0 ? 0 : 1.0 - (double)WildcardDistance(ocr, key) / max;
    }

    /// <summary>
    /// 読めた文字が、名前の文字を順番どおりに拾ったもの（読み落としだけで読み違いが無い）か。
    /// 短い断片は当てにならないので、<see cref="MinFragmentLength"/> 文字以上かつ名前の半分以上のときに限る。
    /// </summary>
    private static bool IsFragmentOf(string ocr, string key)
    {
        if (ocr.Length < MinFragmentLength || ocr.Length >= key.Length || ocr.Length * 2 < key.Length) return false;
        int j = 0;
        foreach (var c in ocr)
        {
            while (j < key.Length && !(char.IsDigit(c) || c == key[j])) j++; // 数字＝読めなかった文字＝任意文字
            if (j == key.Length) return false;
            j++;
        }
        return true;
    }

    /// <summary>レーベンシュタイン距離。ocr側の数字は任意文字に0コストで一致する。</summary>
    private static int WildcardDistance(string ocr, string key)
    {
        int n = ocr.Length, m = key.Length;
        var prev = new int[m + 1];
        var cur = new int[m + 1];
        for (int j = 0; j <= m; j++) prev[j] = j;
        for (int i = 1; i <= n; i++)
        {
            cur[0] = i;
            var c = ocr[i - 1];
            bool wild = char.IsDigit(c); // 読めなかった文字＝任意文字
            for (int j = 1; j <= m; j++)
            {
                int sub = wild || c == key[j - 1] ? 0 : 1;
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + sub);
            }
            (prev, cur) = (cur, prev);
        }
        return prev[m];
    }
}
