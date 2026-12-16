using System.Runtime.Intrinsics;
using CommunityToolkit.HighPerformance;
using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Encoder.Sampling;

namespace UBCodec.Core.Encoder;

public class MotionCompensation
{
    private readonly SubpixelSampler _sampler = new();

    public float ComputeResidual(Span2D<byte> referenceRegion, Span2D<byte> targetBlock, MotionEstimation.MotionVector motionVectorOffset, Span2D<byte> output)
    {
        var blockSize = targetBlock.Width;
        
        var predictedBlock = _sampler
            .Crop(referenceRegion, motionVectorOffset.X, motionVectorOffset.Y, blockSize)
            .AsSpan2D();

        int vecSize = Vector256<byte>.Count;
        var sad = Vector256<uint>.Zero;
        
        for (int r = 0; r < blockSize; r++)
        {
            var targetRow = targetBlock.GetRowSpan(r);
            var predictedRow = predictedBlock.GetRowSpan(r);
            var outputRow = output.GetRowSpan(r);

            for (var c = 0; c <= blockSize - vecSize; c += vecSize)
            {
                var v1 = Vector256.Create<byte>(targetRow.Slice(c, vecSize));
                var v2 = Vector256.Create<byte>(predictedRow.Slice(c, vecSize));

                var vMin = Vector256.Min(v1, v2);
                var vMax = Vector256.Max(v1, v2);
                
                // Write output

                var v127 = Vector256.Create((byte)127);
                var v128 = Vector256.Create((byte)128);

                var vPosDiff = Vector256.Min(v1 - vMin, v128);
                var vNegDiff = Vector256.Min(v2 - vMin, v127);

                var vResidual = v128 + vPosDiff - vNegDiff;
                vResidual.CopyTo(outputRow.Slice(c, vecSize));
                
                // Calculate SAD
                
                var vDiff = vMax - vMin;
                
                var (diffLo16, diffHi16) = Vector256.Widen(vDiff);
                var (d0, d1) = Vector256.Widen(diffLo16);
                var (d2, d3) = Vector256.Widen(diffHi16);
                sad += d0 + d1 + d2 + d3;
            }
        }
        
        return Vector256.Sum(sad) / (float) (targetBlock.Width * targetBlock.Height);
    }
}