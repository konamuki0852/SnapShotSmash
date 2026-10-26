using System.Globalization;
using SmashSnapShot.Wpf.Converters;
using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>ショートスタジオの決まりごとの検証（TC-06d）。</summary>
public class StudioRulesTests
{
    private static readonly DateTime Recorded = new(2026, 10, 10, 17, 17, 41);

    [Fact]
    public void Match_comments_use_tokens_so_values_come_from_the_match()
    {
        var values = new TokenValues(OpponentFighter: "マリオ", Gsp: 16_361_057);

        Assert.Equal(["マリオ戦", "世界戦闘力: 16,361,057"], StudioRules.MatchCommentTemplates.Select(t => TokenResolver.Resolve(t, values)));
    }

    [Fact]
    public void OutputFolder_is_short_folder_of_the_recording_date()
    {
        Assert.Equal(@"D:\保存\ショート\2026\10\10", StudioRules.OutputFolder(@"D:\保存", Recorded));
    }

    [Theory]
    [InlineData("プリン", "マリオ", "#スマブラSP #プリン #マリオ")]
    [InlineData(null, " ", "#スマブラSP #(キャラ) #(キャラ)")]
    public void Tags_list_my_and_opponent_fighters(string? me, string? opponent, string expected)
    {
        Assert.Equal(expected, StudioRules.Tags(me, opponent));
    }

    [Fact]
    public void NextCandidate_prefers_later_wins_and_skips_started_and_missing()
    {
        var current = Match(10, 5);
        var candidates = new[] { Match(11, 3), current, Match(12, 7), Match(13, 9), Match(14, 12) };

        Assert.Equal(12, StudioRules.NextCandidate(candidates, current, new HashSet<long>(), _ => true)!.Id);
        Assert.Equal(13, StudioRules.NextCandidate(candidates, current, new HashSet<long> { 12 }, _ => true)!.Id);
        Assert.Equal(14, StudioRules.NextCandidate(candidates, current, new HashSet<long> { 12 }, p => !p.EndsWith("13.mp4"))!.Id);
        Assert.Equal(11, StudioRules.NextCandidate(candidates, current, new HashSet<long> { 12, 13, 14 }, _ => true)!.Id);
        Assert.Null(StudioRules.NextCandidate([current], current, new HashSet<long>(), _ => true));
    }

    [Theory]
    [InlineData("rec_Y_#スマブラSP.mp4", "rec_Y_#スマブラSP.mp4")]
    [InlineData("  rec:1  ", "rec1.mp4")]
    [InlineData("", "short.mp4")]
    public void NormalizeFileName_sanitizes_and_keeps_mp4(string input, string expected)
    {
        Assert.Equal(expected, StudioRules.NormalizeFileName(input));
    }

    [Fact]
    public void TokenTextConverter_resolves_only_when_values_are_given()
    {
        var converter = new TokenTextConverter();
        var values = new TokenValues(OpponentFighter: "マリオ");

        Assert.Equal("マリオ戦", converter.Convert(["{相手キャラ}戦", values], typeof(string), null!, CultureInfo.InvariantCulture));
        Assert.Equal("{相手キャラ}戦", converter.Convert(["{相手キャラ}戦", null!], typeof(string), null!, CultureInfo.InvariantCulture));
    }

    private static MatchRecord Match(long id, int no) => new(
        id, 1, "rec", @"C:\rec.mp4", Recorded, no, no * 300, (no * 300) + 180, 180, Recorded.AddSeconds(no * 300),
        $@"C:\clips\{id}.mp4", null, new MatchInfo(MatchOutcome.Win), false, Recorded);
}
