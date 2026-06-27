using SmashSnapShot.Wpf.Models;

namespace SmashSnapShot.Tests;

public class FileSizeFormatTests
{
    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(1023, "1023 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1 MB")]
    [InlineData(1572864, "1.5 MB")]
    [InlineData(1073741824, "1 GB")]
    public void Humanize_formats_expected(long bytes, string expected)
    {
        Assert.Equal(expected, FileSizeFormat.Humanize(bytes));
    }

    [Fact]
    public void Humanize_negative_returns_empty()
    {
        Assert.Equal("", FileSizeFormat.Humanize(-1));
    }
}
