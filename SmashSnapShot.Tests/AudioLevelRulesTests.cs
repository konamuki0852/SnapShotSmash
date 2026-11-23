using SmashSnapShot.Wpf.Models;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>
/// 録画設定の違いの吸収（TC-24a・TC-24c。NFR-12）: 音量の下見で決める検出のしかた（音声トラック・しきい値の補正・暗転への切替）と、
/// 試合ファイルの先頭の余り・音声トラックの順。
/// </summary>
public sealed class AudioLevelRulesTests
{
    private const double UserDb = -72;

    // ---- 音量の様子 ----

    [Fact]
    public void Profile_takes_median_and_floor_and_treats_minus_infinity_as_minimum()
    {
        var levels = Enumerable.Repeat(-30.0, 980).Concat(Enumerable.Repeat(double.NegativeInfinity, 20)).ToList();

        var profile = AudioLevelRules.Profile(levels)!;

        Assert.Equal(-30, profile.MedianDb);
        Assert.Equal(-120, profile.FloorDb); // 0.5 パーセンタイル＝切れ目の静けさ
        Assert.Null(AudioLevelRules.Profile([]));
    }

    [Fact]
    public void ParseTimedLevels_reads_time_and_rms_lines_of_ffmpeg_astats()
    {
        const string output = "frame:0    pts:0       pts_time:0\r\nlavfi.astats.Overall.Peak_level=-28.75\r\n"
            + "frame:1    pts:2400    pts_time:0.05\r\nlavfi.astats.Overall.Peak_level=-inf\r\n";

        Assert.Equal([new TimedLevel(0, -28.75), new TimedLevel(0.05, -120)], AudioLevelRules.ParseTimedLevels(output));
    }

    // ---- しきい値の補正と暗転への切替 ----

    [Fact]
    public void Standard_recording_keeps_the_user_threshold()
    {
        var plan = AudioLevelRules.Plan([new AudioLevelProfile(-19, -90.3)], UserDb); // 50ms ごとの最大振幅の中央値と床

        Assert.False(plan.UseBlack);
        Assert.Equal(-72, plan.ThresholdDb);
    }

    [Fact]
    public void Quieter_recording_lowers_the_threshold_by_the_same_amount()
    {
        var plan = AudioLevelRules.Plan([new AudioLevelProfile(-39, -120)], UserDb); // OBS の音量 -20dB

        Assert.False(plan.UseBlack);
        Assert.Equal(-89, plan.ThresholdDb); // 音量の差 -20dB のうち不感帯 3dB を超えた -17dB だけ下げる。試合中の静かな場面（-73dB）を無音と誤らない
    }

    [Theory]
    [InlineData(-16.5)]
    [InlineData(-21.5)]
    public void Small_volume_differences_keep_the_user_threshold(double median)
    {
        var plan = AudioLevelRules.Plan([new AudioLevelProfile(median, -90)], -60); // 利用者が -60dB に調整

        Assert.Equal(-60, plan.ThresholdDb); // ±3dB 以内の音量の揺れでは動かさない
    }

    [Fact]
    public void Noisy_recording_raises_the_threshold_just_above_the_floor()
    {
        var plan = AudioLevelRules.Plan([new AudioLevelProfile(-19.4, -62.3)], UserDb); // -60dBFS の雑音

        Assert.False(plan.UseBlack);
        Assert.Equal(-56.3, plan.ThresholdDb, 1); // 切れ目の雑音の山（-58.7dB まで）は拾い、試合中の最小（-52.8dB）は拾わない
    }

    [Fact]
    public void Switches_to_black_when_silence_cannot_be_told_from_play()
    {
        var plan = AudioLevelRules.Plan([new AudioLevelProfile(-19.4, -52.5)], UserDb); // -50dBFS の雑音（山が試合中の静かな場面と重なる）

        Assert.True(plan.UseBlack);
    }

    [Fact]
    public void Uses_the_loudest_track_and_switches_to_black_without_audio()
    {
        var track2 = AudioLevelRules.Plan([new AudioLevelProfile(-120, -120), new AudioLevelProfile(-19, -90)], UserDb);
        Assert.Equal((false, 1), (track2.UseBlack, track2.TrackIndex)); // ゲーム音が 2 本目のトラック

        Assert.True(AudioLevelRules.Plan([new AudioLevelProfile(-120, -120)], UserDb).UseBlack); // 全部無音
        Assert.True(AudioLevelRules.Plan([], UserDb).UseBlack);                                // 音声トラックなし
        Assert.True(AudioLevelRules.Plan([null], UserDb).UseBlack);                            // 測れなかった
    }

    [Theory]
    [InlineData(new[] { 200.0, 400.0, 600.0 }, 700, false)]
    [InlineData(new[] { 100.0 }, 800, true)]        // 100〜800 の 700 秒
    [InlineData(new double[0], 650, true)]          // 切れ目なし・650 秒
    [InlineData(new double[0], 500, false)]
    public void HasOverlongSegment_finds_spans_over_600_seconds(double[] cuts, double duration, bool expected)
    {
        Assert.Equal(expected, AudioLevelRules.HasOverlongSegment(cuts, duration));
    }

    [Fact]
    public void Full_scan_needs_black_of_at_least_0_3_seconds()
    {
        Assert.Equal(0.3, AudioLevelRules.FullScanMinBlack(0.05));
        Assert.Equal(0.5, AudioLevelRules.FullScanMinBlack(0.5));
    }

    // ---- 試合ファイル（TC-24c） ----

    [Theory]
    [InlineData(169.75, 250.97, 419.12, 1.6)]   // キーフレームから切り出した分だけ長い
    [InlineData(168.15, 250.97, 419.12, 0)]     // 余りなし（以前の切り出し）
    [InlineData(200.0, 250.97, 419.12, 0)]      // 10 秒を超える差は取り違えとみなす
    [InlineData(0, 250.97, 419.12, 0)]          // 長さが分からない
    public void ClipLeadSeconds_is_file_length_minus_match_length(double clip, double start, double end, double expected)
    {
        Assert.Equal(expected, AnalysisRules.ClipLeadSeconds(clip, start, end), 2);
    }

    [Fact]
    public void ClipLeadSeconds_is_zero_without_start_and_end()
    {
        Assert.Equal(0, AnalysisRules.ClipLeadSeconds(170, null, null)); // v1.x から移した試合
    }

    [Fact]
    public void Clip_audio_puts_the_game_track_first()
    {
        Assert.Equal([1, 0], VideoCutterService.ClipAudioOrder(1, 2));
        Assert.Equal([0, 1, 2], VideoCutterService.ClipAudioOrder(0, 3));
        Assert.Equal([0], VideoCutterService.ClipAudioOrder(0, 0)); // 音声トラックの数が分からない
    }
}
