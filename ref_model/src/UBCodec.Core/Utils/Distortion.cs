using System.Numerics;
using CommunityToolkit.HighPerformance;
using UBCodec.Core.Encoder;

namespace UBCodec.Core.Utils;

public readonly record struct FrameMetrics
{
    public double LumaPsnr { get; init; }

    public double WeightedPsnr { get; init; }

    public double Bpp { get; init; }

    public bool Lossless => double.IsPositiveInfinity(LumaPsnr)
                            && double.IsPositiveInfinity(WeightedPsnr);

    public void PrintSummary()
    {
        Console.WriteLine("Frame metrics:");
        Console.WriteLine($"- BPP: {Bpp:F3}");
        Console.WriteLine($"- Luma PSNR: {LumaPsnr:F2} dB");
        Console.WriteLine($"- Weighted PSNR: {WeightedPsnr:F2} dB");
    }
}

public static class Distortion
{
    public static long SumSquaredDiff(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        long result = 0;
        var i = 0;
        var vecSize = Vector<byte>.Count;
        
        if (Vector.IsHardwareAccelerated && a.Length >= vecSize)
        {
            var acc = Vector<uint>.Zero;

            for (; i <= a.Length - vecSize; i += vecSize)
            {
                var va = new Vector<byte>(a.Slice(i));
                var vb = new Vector<byte>(b.Slice(i));

                // Cross-platform absolute difference: Max - Min.
                var diff = Vector.Subtract(Vector.Max(va, vb), Vector.Min(va, vb));

                // Widen bytes -> ushort, then ushort -> uint so squaring 255^2 fits.
                Vector.Widen(diff, out Vector<ushort> d0, out Vector<ushort> d1);
                Vector.Widen(d0, out Vector<uint> d0Lo, out Vector<uint> d0Hi);
                Vector.Widen(d1, out Vector<uint> d1Lo, out Vector<uint> d1Hi);

                acc = Vector.Add(acc, d0Lo * d0Lo);
                acc = Vector.Add(acc, d0Hi * d0Hi);
                acc = Vector.Add(acc, d1Lo * d1Lo);
                acc = Vector.Add(acc, d1Hi * d1Hi);
            }

            result += Vector.Sum(acc);
        }

        // Scalar tail for remaining elements.
        for (; i < a.Length; i++)
        {
            int d = a[i] - b[i];
            result += (long)d * d;
        }

        return result;
    }

    public static double MSE(byte[,] a, byte[,] b)
    {
        if (a.GetLength(0) != b.GetLength(0) || a.GetLength(1) != b.GetLength(1))
            throw new ArgumentException("Planes must have identical dimensions.");

        int width = a.GetLength(0);
        int height = a.GetLength(1);

        var sa = new Span2D<byte>(a);
        var sb = new Span2D<byte>(b);

        long ssd = 0;
        for (int x = 0; x < width; x++)
        {
            ssd += SumSquaredDiff(sa.GetRowSpan(x), sb.GetRowSpan(x));
        }

        return (double)ssd / (width * height);
    }

    /// <summary>PSNR in dB from an MSE value. +Infinity when lossless (MSE == 0).</summary>
    ///
    /// Rough reference scale (8-bit luma):
    ///   PSNR (dB)   Perceived quality
    ///   40+         Very good to lossless (MSE &lt; ~6.5)
    ///   30-40       Good; visible but minor artifacts
    ///   25-30       Fair/poor; clearly lossy, blockiness visible
    ///   -25         Poor to bad
    public static double PSNR(double mse)
        => mse <= 0 ? double.PositiveInfinity : 10.0 * Math.Log10(255.0 * 255.0 / mse);
    
    public static FrameMetrics CollectMetrics(PlanarImage orig, PlanarImage decoded, int byteCount)
    {
        var lumaPsnr = PSNR(MSE(orig.LBuffer, decoded.LBuffer));
        var c1Psnr = PSNR(MSE(orig.C1Buffer, decoded.C1Buffer));
        var c2Psnr = PSNR(MSE(orig.C2Buffer, decoded.C2Buffer));

        return new FrameMetrics
        {
            LumaPsnr = lumaPsnr,
            WeightedPsnr = (6 * lumaPsnr + c1Psnr + c2Psnr) / 8,
            Bpp = byteCount * 8.0 / (orig.Width * orig.Height),
        };
    }
}
