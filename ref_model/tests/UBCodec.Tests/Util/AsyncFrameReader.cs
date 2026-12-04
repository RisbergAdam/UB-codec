using UBCodec.Core.Encoder;

namespace UBCodec.Tests.Util;

using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Core.Utils;

public sealed class AsyncFrameReader(int uvDownsample, int prefetchCount = 4)
{
    public async IAsyncEnumerable<(int Index, PlanarImage Frame)> ReadAllAsync(
        string[] frameFiles,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var channel = Channel.CreateBounded<(int, PlanarImage)>(new BoundedChannelOptions(prefetchCount)
        {
            SingleWriter = true,
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait
        });

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var producerToken = linkedCts.Token;

        // Start background preloading immediately
        var producerTask = Task.Run(async () =>
        {
            try
            {
                for (var i = 0; i < frameFiles.Length; i++)
                {
                    producerToken.ThrowIfCancellationRequested();

                    using var bitmap = ImageUtils.ReadPng(frameFiles[i]);
                    var planar = PlanarImage.FromBitmap(bitmap, uvDownsample);

                    await channel.Writer.WriteAsync((i, planar), producerToken);
                }
                channel.Writer.Complete();
            }
            catch (Exception ex)
            {
                channel.Writer.Complete(ex);
            }
        }, producerToken);

        try
        {
            await foreach (var item in channel.Reader.ReadAllAsync(ct))
            {
                yield return item;
            }
        }
        finally
        {
            linkedCts.Cancel();
            try { await producerTask; }
            catch (OperationCanceledException) { }
        }
    }
}