using System.IO;
using System.Net;
using System.Net.Http;

namespace SmashSnapShot.Wpf.Services.YouTube;

/// <summary>
/// ストリームを送信しつつ、送信済みバイトから進捗（0-100）を通知する <see cref="HttpContent"/>。
/// アップロードのプログレスバー用。
/// </summary>
internal sealed class ProgressStreamContent(Stream source, long length, IProgress<double>? progress) : HttpContent
{
    private const int BufferSize = 81920;

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];
        long sent = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            sent += read;
            if (length > 0)
            {
                progress?.Report(Math.Min(100.0, sent * 100.0 / length));
            }
        }
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override bool TryComputeLength(out long computedLength)
    {
        computedLength = length;
        return true;
    }
}
