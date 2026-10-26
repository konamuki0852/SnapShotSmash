using SmashSnapShot.Wpf.Models.ShortForm;
using SmashSnapShot.Wpf.ViewModels;

namespace SmashSnapShot.Tests;

/// <summary>設定（SCR-19）の決まりごとの検証: ファイル名の部品・ショートの既定・固定タグ（TC-08a）。</summary>
public sealed class SettingsRulesTests
{
    // ---- ファイル名の部品 ----

    [Fact]
    public void Parse_puts_used_parts_first_and_unused_parts_last()
    {
        var parts = FileNameParts.Parse("{番号}_{録画名}_{勝敗}");

        Assert.Equal(
            [("{番号}", true), ("{録画名}", true), ("{勝敗}", true), ("{世界戦闘力}", false)],
            parts.Select(p => (p.Token, p.IsIncluded)));
    }

    [Fact]
    public void Parse_reads_an_invalid_pattern_as_the_default()
    {
        var parts = FileNameParts.Parse("{世界戦闘力}_{勝敗}");

        Assert.Equal(FileNameParts.Tokens, parts.Select(p => p.Token));
        Assert.All(parts, p => Assert.True(p.IsIncluded));
    }

    [Fact]
    public void Compose_skips_excluded_parts_but_keeps_required_ones()
    {
        var pattern = FileNameParts.Compose(
        [
            new("{録画名}", false),
            new("{勝敗}", true),
            new("{番号}", true),
            new("{世界戦闘力}", false),
        ]);

        Assert.Equal("{録画名}_{勝敗}_{番号}", pattern);
    }

    [Fact]
    public void Example_follows_the_pattern()
    {
        Assert.Equal("2026-10-10 17-17-41_052_16358470_W.mp4", FileNameParts.Example("{録画名}_{番号}_{世界戦闘力}_{勝敗}"));
        Assert.Equal("W_2026-10-10 17-17-41_052.mp4", FileNameParts.Example("{勝敗}_{録画名}_{番号}"));
    }

    // ---- ショートの既定 ----

    [Fact]
    public void Ensure_fills_studio_defaults_only_when_empty()
    {
        var settings = new ShortFormSettings();

        ShortDefaults.Ensure(settings);

        var preset = PresetCatalog.Get(ShortFormPreset.YouTubeShorts);
        Assert.True(settings.HasData);
        Assert.Equal((preset.StatusBarH, preset.TitleH), (settings.StatusBarH, settings.TitleH));
        Assert.Single(settings.TitleLines);
        Assert.Equal(44, Assert.Single(settings.CommentLines).FontSize);

        settings.Fps = 60;
        ShortDefaults.Ensure(settings);
        Assert.Equal(60, settings.Fps);
    }

    [Fact]
    public void SetTitleText_replaces_text_and_copies_the_last_style_to_new_lines()
    {
        var settings = new ShortFormSettings { TitleLines = [new TextLine { Text = "a", FontSize = 80, Color = "FF0000" }] };

        ShortDefaults.SetTitleText(settings, "100日後に\r\nVIP入りする\n{相手キャラ}戦");

        Assert.Equal(["100日後に", "VIP入りする", "{相手キャラ}戦"], settings.TitleLines.Select(l => l.Text));
        Assert.All(settings.TitleLines, l => Assert.Equal((80d, "FF0000"), (l.FontSize, l.Color)));

        ShortDefaults.SetTitleText(settings, "");
        Assert.Equal("", Assert.Single(settings.TitleLines).Text);
    }

    // ---- 固定タグ ----

    [Fact]
    public void Tag_text_is_split_trimmed_and_deduplicated()
    {
        var tags = TagListText.Parse(" #スマブラSP, shorts、＃VIP\nvip ,, ");

        Assert.Equal(["スマブラSP", "shorts", "VIP"], tags);
        Assert.Equal("スマブラSP, shorts, VIP", TagListText.Format(tags));
    }
}
