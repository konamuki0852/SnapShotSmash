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
}
