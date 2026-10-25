using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>勝敗のトークン変換・ファイル名サフィックス付与/解析の検証。</summary>
public class WinLoseParsingTests
{
    [Theory]
    [InlineData(MatchOutcome.Win, "win")]
    [InlineData(MatchOutcome.Lose, "lose")]
    [InlineData(MatchOutcome.Unknown, "unknown")]
    public void ToToken_and_FromToken_round_trip(MatchOutcome outcome, string token)
    {
        Assert.Equal(token, WinLoseParsing.ToToken(outcome));
        Assert.Equal(outcome, WinLoseParsing.FromToken(token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    public void FromToken_unknown_input_is_null(string? token)
    {
        Assert.Null(WinLoseParsing.FromToken(token));
    }

    [Theory]
    [InlineData(MatchOutcome.Win, "_W")]
    [InlineData(MatchOutcome.Lose, "_L")]
    [InlineData(MatchOutcome.Unknown, "")]
    public void FileSuffix_matches_outcome(MatchOutcome outcome, string suffix)
    {
        Assert.Equal(suffix, WinLoseParsing.FileSuffix(outcome));
    }

    [Theory]
    [InlineData("win", "勝ち")]
    [InlineData("lose", "負け")]
    [InlineData("unknown", "判定不可")]
    [InlineData(null, "")]
    public void DisplayText_maps_token(string? token, string text)
    {
        Assert.Equal(text, WinLoseParsing.DisplayText(token));
    }

    [Fact]
    public void ApplyToFileName_appends_suffix()
    {
        Assert.Equal("clip_001_W.mp4", WinLoseParsing.ApplyToFileName("clip_001.mp4", MatchOutcome.Win));
        Assert.Equal("clip_001_L.mp4", WinLoseParsing.ApplyToFileName("clip_001.mp4", MatchOutcome.Lose));
    }

    [Fact]
    public void ApplyToFileName_replaces_existing_suffix()
    {
        Assert.Equal("clip_001_W.mp4", WinLoseParsing.ApplyToFileName("clip_001_L.mp4", MatchOutcome.Win));
    }

    [Fact]
    public void ApplyToFileName_unknown_strips_suffix()
    {
        Assert.Equal("clip_001.mp4", WinLoseParsing.ApplyToFileName("clip_001_W.mp4", MatchOutcome.Unknown));
        Assert.Equal("clip_001.mp4", WinLoseParsing.ApplyToFileName("clip_001.mp4", MatchOutcome.Unknown));
    }

    [Theory]
    [InlineData("clip_001_W.mp4", MatchOutcome.Win)]
    [InlineData("clip_001_L.mp4", MatchOutcome.Lose)]
    [InlineData("clip_001_16240037_W.mp4", MatchOutcome.Win)] // GSP の後ろに勝敗
    public void TryParseFromFileName_reads_trailing_suffix(string name, MatchOutcome expected)
    {
        Assert.True(WinLoseParsing.TryParseFromFileName(name, out var outcome));
        Assert.Equal(expected, outcome);
    }

    [Theory]
    [InlineData("clip_001.mp4")]
    [InlineData("clip_001_16240037.mp4")]
    [InlineData(null)]
    public void TryParseFromFileName_absent_is_false(string? name)
    {
        Assert.False(WinLoseParsing.TryParseFromFileName(name, out _));
    }
}
