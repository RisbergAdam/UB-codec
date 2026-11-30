namespace UBCodec.Core.Encoder.Sampling;

public interface ISampler
{
    public byte[,] Crop(byte[,] input, float x, float y, int size);
}