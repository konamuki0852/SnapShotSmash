using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

public class FighterNamesTests
{
    [Theory]
    [InlineData("Mr. Game & Watch", "MRGAMEWATCH")] // 記号/空白除去・大文字化
    [InlineData("Donkey Kong", "DONKEYKONG")]
    [InlineData("R0B", "ROB")]                        // 0 → O（オー）
    [InlineData("0LIMAR", "OLIMAR")]                  // 先頭の0もO
    [InlineData(null, "")]
    [InlineData("", "")]
    public void Normalize_StripsNonAlnum_Uppercases_ZeroToO(string? input, string expected)
        => Assert.Equal(expected, FighterNames.Normalize(input));

    [Fact]
    public void ToJapaneseFromTokens_ExactSingleToken()
        => Assert.Equal("マリオ", FighterNames.ToJapaneseFromTokens(new[] { "MARIO" }));

    [Fact]
    public void ToJapaneseFromTokens_ConcatenatesMultipleTokens()
        => Assert.Equal("ドンキーコング", FighterNames.ToJapaneseFromTokens(new[] { "DONKEY", "KONG" }));

    [Fact]
    public void ToJapaneseFromTokens_ZeroReadAsO_StillMatches()
        => Assert.Equal("マリオ", FighterNames.ToJapaneseFromTokens(new[] { "MARI0" })); // 0→O → MARIO

    [Fact]
    public void ToJapaneseFromTokens_DigitActsAsWildcard()
        => Assert.Equal("ルイージ", FighterNames.ToJapaneseFromTokens(new[] { "LUIG1" })); // 1=任意文字 → LUIGI

    [Theory]
    [InlineData("NG ROO", "キングクルール")]           // 2 行（KING K. / ROOL）の各行の一部だけ読めた（ROO 単独は ROY に近い）
    [InlineData("YOUNG", "こどもリンク")]               // 2 行（YOUNG / LINK）の 2 行目を読み落とした
    [InlineData("PIKMIN", "ピクミン＆オリマー")]         // 2 行（PIKMIN / & OLIMAR）の 2 行目を読み落とした
    [InlineData("WORD FIGHTER", "剣術Mii")]              // 2 行（Mii / SWORD FIGHTER）の一部だけ読めた（FIGHTER 単独は RICHTER に近い）
    [InlineData("TOO2 NK", "トゥーンリンク")]             // 読めなかった文字（数字）を含む断片
    [InlineData("HOMURA", "ホムラ／ヒカリ")]             // 2 行（HOMURA / HIKARI）の 2 行目を読み落とした
    public void ToJapaneseFromTokens_TwoLineNameReadPartially(string tokens, string expected)
        => Assert.Equal(expected, FighterNames.ToJapaneseFromTokens(tokens.Split(' ')));

    [Fact]
    public void ToJapaneseFromTokens_FragmentWithMisreading_IsNotCreditedAsPartOfName()
        => Assert.NotEqual("格闘Mii", FighterNames.ToJapaneseFromTokens(new[] { "Mii", "RD", "TE" })); // MIIRDTE は MIIBRAWLER の一部ではない

    [Fact]
    public void ToJapaneseFromTokens_FragmentFittingSeveralFighters_ReturnsNull()
        => Assert.Null(FighterNames.ToJapaneseFromTokens(new[] { "Mii", "ER" })); // MIIGUNNER とも MIIBRAWLER とも取れる

    [Theory]
    [InlineData("NG")]   // 短い断片はどの名前にもありふれているので当てない
    [InlineData("LI")]
    public void ToJapaneseFromTokens_ShortFragment_ReturnsNull(string token)
        => Assert.Null(FighterNames.ToJapaneseFromTokens(new[] { token }));

    [Fact]
    public void ToJapaneseFromTokens_ExactShortName_BeatsLongerNameContainingIt()
        => Assert.Equal("リンク", FighterNames.ToJapaneseFromTokens(new[] { "LINK" })); // TOONLINK・YOUNGLINK ではない

    [Theory]
    [InlineData("ROCKMAN", "ロックマン")]
    [InlineData("KAMUI", "カムイ")]
    [InlineData("GEKKOUGA", "ゲッコウガ")]
    public void ToJapaneseFromTokens_JapaneseVersionDisplayName(string token, string expected)
        => Assert.Equal(expected, FighterNames.ToJapaneseFromTokens(new[] { token }));

    [Theory]
    [InlineData("KOOPAJR", "クッパJr.")]       // KOOPA Jr.（KOOPA＝クッパに近いが別キャラ）
    [InlineData("PACKUN FLOWER", "パックンフラワー")] // PACKUN 単独は PACMAN に近い
    [InlineData("SHIZUE", "しずえ")]
    [InlineData("MURABITO", "むらびと")]
    [InlineData("REFLET", "ルフレ")]
    [InlineData("ROBOT", "ロボット")]
    [InlineData("ROSETTA CHIKO", "ロゼッタ＆チコ")]
    [InlineData("BLACK PIT", "ブラックピット")]
    [InlineData("LUDWIG", "クッパJr.")]          // クッパJr. のカラー違い（コクッパ）は本人の名前が出る
    public void ToJapaneseFromTokens_MoreJapaneseVersionDisplayNames(string tokens, string expected)
        => Assert.Equal(expected, FighterNames.ToJapaneseFromTokens(tokens.Split(' ')));

    [Theory]
    [InlineData("DARK SAMUS", "ダークサムス")]           // SAMUS 単独でもサムスに完全一致する
    [InlineData("ZEROSUIT SAMUS", "ゼロスーツサムス")]
    [InlineData("TOON LINK", "トゥーンリンク")]           // LINK 単独でもリンクに完全一致する
    public void ToJapaneseFromTokens_AllRowsWinOverOneRowOnTie(string tokens, string expected)
        => Assert.Equal(expected, FighterNames.ToJapaneseFromTokens(tokens.Split(' ')));

    [Fact]
    public void BestMatchFromTokens_TokenWithUnreadLetter_IsNotAnExactMatch()
    {
        // 数字（読めなかった字）を除いた DK が DK に完全一致していた（OO2 → OO なども同じ）
        var (_, score) = FighterNames.BestMatchFromTokens(new[] { "DK2" });
        Assert.True(score < 1.0);
    }

    [Fact]
    public void ToJapaneseFromTokens_NoMatch_ReturnsNull()
        => Assert.Null(FighterNames.ToJapaneseFromTokens(new[] { "QQQQQQQQ" }));

    [Fact]
    public void ToJapanese_Unknown_ReturnsOriginal()
        => Assert.Equal("QQQQQQQQ", FighterNames.ToJapanese("QQQQQQQQ"));

    [Fact]
    public void BestMatchFromTokens_ReturnsScore()
    {
        var (jp, score) = FighterNames.BestMatchFromTokens(new[] { "MARIO" });
        Assert.Equal("マリオ", jp);
        Assert.Equal(1.0, score, 3); // 完全一致
    }

    [Fact]
    public void Vote_PicksMajorityAcrossFrames()
    {
        // 3フレーム中2フレームが MARIO、1フレームがノイズ（不一致）→ マリオ
        var frames = new IReadOnlyList<string>[]
        {
            new[] { "MARIO" },
            new[] { "MARIO" },
            new[] { "QQQQQQQQ" },
        };
        Assert.Equal("マリオ", FighterNames.Vote(frames));
    }

    [Fact]
    public void Vote_IgnoresFramesWithoutMatch()
    {
        // 名前が読めたフレームが1つでも採用される（読めない側は無視）
        var frames = new IReadOnlyList<string>[]
        {
            Array.Empty<string>(),
            new[] { "ZZZZ" },
            new[] { "LINK" },
        };
        Assert.Equal("リンク", FighterNames.Vote(frames));
    }

    [Fact]
    public void Vote_AllUnmatched_ReturnsNull()
    {
        var frames = new IReadOnlyList<string>[] { new[] { "ZZZZ" }, Array.Empty<string>() };
        Assert.Null(FighterNames.Vote(frames));
    }
}
