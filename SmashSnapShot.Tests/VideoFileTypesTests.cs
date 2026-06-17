using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Tests;

public class VideoFileTypesTests
{
    [Theory]
    [InlineData(@"C:\videos\rec.mp4", true)]
    [InlineData(@"C:\videos\rec.MP4", true)]   // 大文字小文字を無視
    [InlineData(@"C:\videos\clip.mov", true)]
    [InlineData(@"rec.mkv", true)]
    [InlineData(@"rec.m2ts", true)]
    [InlineData(@"rec.webm", true)]
    [InlineData(@"C:\videos\rec.txt", false)]
    [InlineData(@"C:\videos\rec.exe", false)]  // 想定外拡張子は拒否
    [InlineData(@"C:\videos\noext", false)]
    [InlineData(@"C:\videos\rec.mp4.exe", false)] // 二重拡張子の偽装は最終拡張子で判定
    public void IsAllowed(string path, bool expected)
        => Assert.Equal(expected, VideoFileTypes.IsAllowed(path));
}
