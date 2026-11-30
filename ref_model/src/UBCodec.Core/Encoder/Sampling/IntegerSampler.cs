using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder.Sampling;

public class IntegerSampler : ISampler
{
    public FlameRecorder Recorder { get; set; }
    
    public byte[,] Crop(byte[,] input, float x, float y, int size)
    {
        var ix = (int)x;
        var iy = (int)y;
        
        using var _ = Recorder?.Scope("int_crop");
        
        var width = input.GetLength(0);
        var height = input.GetLength(1);
        
        var result = new byte[size, size];
        for (int r = 0; r < size; r++)
        {
            int clampedY =  Math.Clamp(iy + r, 0, height-1);
            for (int c = 0; c < size; c++)
            {
                int sampleX = Math.Clamp(ix + c, 0, width-1);
                result[c, r] = input[sampleX, clampedY];
            }
        }
        return result;
    }
}