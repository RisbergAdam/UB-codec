using CommunityToolkit.HighPerformance;

namespace UBCodec.Core.Encoder.Sampling;

public interface ISampler
{
    public byte[,] Crop(Span2D<byte> input, float x, float y, int size);
}