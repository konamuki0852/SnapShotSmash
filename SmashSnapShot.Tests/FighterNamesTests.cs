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
