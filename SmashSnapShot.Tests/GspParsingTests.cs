using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

/// <summary>TC-13a/13b: GSP 値のパースとファイル名への付与・置換。</summary>
public class GspParsingTests
{
    [Theory]
    [InlineData("8,980,527", 8_980_527)]           // 7 桁
    [InlineData("16,110,094", 16_110_094)]          // 8 桁
    [InlineData("1,000,000", 1_000_000)]            // 下限
    [InlineData("99,999,999", 99_999_999)]          // 上限
    [InlineData("世界戦闘力 8,980,527", 8_980_527)] // ラベル混入
    [InlineData(" 8,980,527 ", 8_980_527)]          // 空白
    [InlineData("8, 980, 527", 8_980_527)]          // OCR がカンマ後に空白を入れる
    public void TryParse_accepts_valid_gsp(string text, long expected)
    {
        Assert.True(GspParsing.TryParse(text, out var gsp));
        Assert.Equal(expected, gsp);
    }

    [Theory]
    [InlineData("")]                // 空
    [InlineData("980,527")]         // 6 桁（カンマ 1 つ）
    [InlineData("8980527")]         // カンマなし
    [InlineData("1,23,456")]        // カンマ位置不正
    [InlineData("123,456,789")]     // 9 桁（長い数値の一部を拾わない）
    [InlineData("1,234,567,890")]   // 10 桁
    [InlineData("No.1 16,110,094 総合 11,812,243")] // 異なる値が複数 → 曖昧
    [InlineData("あいうえお")]      // 数字なし
    public void TryParse_rejects_invalid_gsp(string text)
    {
        Assert.False(GspParsing.TryParse(text, out _));
    }

    [Fact]
    public void ApplyToFileName_appends_suffix_before_extension()
    {
        var result = GspParsing.ApplyToFileName(@"C:\out\20260101_match_003.mp4", 8_980_527);

        Assert.Equal(@"C:\out\20260101_match_003_GSP8980527.mp4", result);
    }

    [Fact]
    public void ApplyToFileName_replaces_existing_suffix()
    {
        var result = GspParsing.ApplyToFileName(@"C:\out\a_GSP123.mp4", 16_110_094);

        Assert.Equal(@"C:\out\a_GSP16110094.mp4", result);
    }

    [Fact]
    public void ApplyToFileName_same_gsp_is_idempotent()
    {
        var once = GspParsing.ApplyToFileName(@"C:\out\a.mp4", 8_980_527);
        var twice = GspParsing.ApplyToFileName(once, 8_980_527);

        Assert.Equal(once, twice);
    }

    [Fact]
    public void Format_uses_comma_grouping()
    {
        Assert.Equal("8,980,527", GspParsing.Format(8_980_527));
    }

    [Theory]
    [InlineData(@"C:\out\2026-08-23 21-04-21_010_16237363.mp4", 16_237_363)] // 分割時命名 {元名}_{連番}_{GSP}
    [InlineData(@"C:\out\game2026_003_1000000.mp4", 1_000_000)]              // 元名に数字を含む
    [InlineData(@"C:\out\clip_GSP8980527.mp4", 8_980_527)]                   // GSP 抽出のリネーム
    [InlineData(@"C:\out\clip_gsp8980527.mp4", 8_980_527)]                   // 大文字小文字は無視
    public void TryParseFromFileName_extracts_gsp(string path, long expected)
    {
        Assert.True(GspParsing.TryParseFromFileName(path, out var gsp));
        Assert.Equal(expected, gsp);
    }

    [Theory]
    [InlineData(@"C:\out\2026-08-23 21-04-21_010.mp4")] // GSP 無し（連番のみ）
    [InlineData(@"C:\out\myvideo.mp4")]                 // 任意名
    [InlineData(@"C:\out\foo_1234567.mp4")]             // 連番区切りが無い → 誤検出しない
    [InlineData("")]                                    // 空
    public void TryParseFromFileName_returns_false_when_absent(string path)
    {
        Assert.False(GspParsing.TryParseFromFileName(path, out _));
    }

    [Theory]
    [InlineData(@"C:\out\2026-08-23 21-04-21_010_16237363_W.mp4", 16_237_363)] // 分割時命名＋勝敗
    [InlineData(@"C:\out\clip_GSP8980527_L.mp4", 8_980_527)]                   // リネーム命名＋勝敗
    public void TryParseFromFileName_tolerates_trailing_winlose(string path, long expected)
    {
        Assert.True(GspParsing.TryParseFromFileName(path, out var gsp));
        Assert.Equal(expected, gsp);
    }

    [Fact]
    public void ApplyToFileName_keeps_winlose_suffix_after_gsp()
    {
        // 勝敗サフィックスがある場合、GSP はその前（GSP→勝敗の順）に入る
        Assert.Equal("clip_001_GSP16240037_W.mp4", GspParsing.ApplyToFileName("clip_001_W.mp4", 16_240_037));
        // 既存 GSP は置換し、勝敗は保持
        Assert.Equal("clip_GSP8980527_L.mp4", GspParsing.ApplyToFileName("clip_GSP111111_L.mp4", 8_980_527));
    }
}
