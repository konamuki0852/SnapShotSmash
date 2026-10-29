using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

/// <summary>キャラ名の語の並べ方の検証（TC-07c）。</summary>
public sealed class OcrServiceTokenTests
{
    private static OcrWord Word(string name, double x, double top, double w = 120, double h = 40) => new(x, top, w, h, name);

    [Fact]
    public void Two_line_names_are_read_top_row_first()
    {
        // 1 行目 KING、2 行目 ROO（2 行目の方が左から始まる）
        var tokens = OcrService.SelectTokens([Word("ROO", 90, 62), Word("KING", 100, 10)]);

        Assert.Equal(["KING", "ROO"], tokens);
    }

    [Fact]
    public void Words_on_the_same_row_are_read_left_to_right()
    {
        // 同じ行で上端が少しずれている（斜体・文字の高さの違い）
        var tokens = OcrService.SelectTokens([Word("KONG", 260, 14), Word("DONKEY", 100, 10)]);

        Assert.Equal(["DONKEY", "KONG"], tokens);
    }

    [Fact]
    public void Small_words_like_the_player_name_are_left_out()
    {
        var tokens = OcrService.SelectTokens([Word("PURIN", 100, 10, 300, 80), Word("oin", 40, 150, 40, 20)]);

        Assert.Equal(["PURIN"], tokens);
    }
}
