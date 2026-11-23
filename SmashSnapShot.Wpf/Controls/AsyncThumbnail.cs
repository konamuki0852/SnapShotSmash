using System.Windows;
using System.Windows.Controls;
using SmashSnapShot.Wpf.Services;

namespace SmashSnapShot.Wpf.Controls;

/// <summary>
/// <see cref="Image"/> にサムネイルを UI スレッド外で読み込んで出す添付プロパティ（PRC-22 (3)・NFR-13）。
/// 覚えている画像はその場で出し、無ければ場所を空けたまま読み込んでから出す。読み終えたときに別の画像を出していれば捨てる
/// （一覧の入れ物の使い回し対策）。使い方: <c>controls:AsyncThumbnail.Path="{Binding ThumbPath}" controls:AsyncThumbnail.DecodeWidth="240"</c>。
/// </summary>
public static class AsyncThumbnail
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path", typeof(string), typeof(AsyncThumbnail), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.RegisterAttached(
        "DecodeWidth", typeof(int), typeof(AsyncThumbnail), new PropertyMetadata(240, OnChanged));

    /// <summary>読み込み先（差し替えて使う。既定はアプリ全体の 1 つ）。</summary>
    internal static ThumbnailCache Cache { get; set; } = ThumbnailCache.Shared;

    public static string? GetPath(DependencyObject element) => (string?)element.GetValue(PathProperty);

    public static void SetPath(DependencyObject element, string? value) => element.SetValue(PathProperty, value);

    public static int GetDecodeWidth(DependencyObject element) => (int)element.GetValue(DecodeWidthProperty);

    public static void SetDecodeWidth(DependencyObject element, int value) => element.SetValue(DecodeWidthProperty, value);

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image)
        {
            return;
        }

        var path = GetPath(image);
        var width = GetDecodeWidth(image);
        if (string.IsNullOrEmpty(path))
        {
            image.Source = null;
            return;
        }

        var cache = Cache;
        image.Source = cache.TryGet(path, width);
        var load = cache.LoadAsync(path, width);
        if (load.IsCompletedSuccessfully)
        {
            Apply(image, path, width, load.Result);
            return;
        }

        _ = load.ContinueWith(
            t => Apply(image, path, width, t.IsCompletedSuccessfully ? t.Result : null),
            CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static void Apply(Image image, string path, int width, System.Windows.Media.ImageSource? loaded)
    {
        // 読み込んでいるあいだに別の画像へ替わっていたら何もしない
        if (GetPath(image) == path && GetDecodeWidth(image) == width && !ReferenceEquals(image.Source, loaded))
        {
            image.Source = loaded;
        }
    }
}
