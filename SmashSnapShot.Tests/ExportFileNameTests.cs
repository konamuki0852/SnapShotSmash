using SmashSnapShot.Wpf.Models.ShortForm;

namespace SmashSnapShot.Tests;

public class ExportFileNameTests
{
    [Fact]
    public void Build_YouTube_UsesY_KeepsHashAndSpace()
    {
        var name = ExportFileName.Build("match01", ShortFormPreset.YouTubeShorts, "#スマブラSP #マリオ");
        Assert.Equal("match01_Y_#スマブラSP #マリオ.mp4", name);
    }

    [Fact]
    public void Build_X_UsesX()
    {
        var name = ExportFileName.Build("rec", ShortFormPreset.X, "#tag");
        Assert.Equal("rec_X_#tag.mp4", name);
    }

    [Fact]
    public void Build_BlankTags_OmitsTagSegment()
    {
        var name = ExportFileName.Build("rec", ShortFormPreset.X, "   ");
        Assert.Equal("rec_X.mp4", name);
    }

    [Fact]
    public void Sanitize_RemovesInvalidChars_KeepsHashAndSpace()
    {
        // / と : は Windows のファイル名禁止文字。# と空白は有効なので残る
        Assert.Equal("abc #d", ExportFileName.Sanitize("a/b:c #d"));
    }

    [Fact]
    public void Sanitize_AllInvalid_FallsBackToShort()
        => Assert.Equal("short", ExportFileName.Sanitize("///"));
}
