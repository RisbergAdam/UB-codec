using CommunityToolkit.HighPerformance;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder.MotionEstimation;

public class SubPixelMotionLK : IMotionEstimator
{
    public IMotionEstimator IntegerEstimator { get; set; }
    
    public EstimatedMotion Estimate(Span2D<byte> source, Span2D<byte> template)
    {
        using var _ = FlameRecorder.Scope("Estimate_SubPixel");
        
        var intEstimate = IntegerEstimator.Estimate(source, template);

        var intMotion = intEstimate.Motion.ScaleTo(0);

        if (intEstimate.Error <= 3f) return intEstimate;
        
        // compute gradients
        var size = template.Height;
        
        var Ix = new int[size-2, size-2];
        var Iy = new int[size-2, size-2];
        var It = new int[size-2, size-2];

        for (var y = 0; y < size - 2; y++)
        for (var x = 0; x < size - 2; x++)
        {
            var x1 = 1 + x; var y1 = 1 + y;
            Ix[x, y] = (template[x1 - 1, y1] - template[x1 + 1, y1])/2;
            Iy[x, y] = (template[x1, y1 - 1] - template[x1, y1 + 1])/2;
            It[x, y] = template[x1, y1] - source[x1 + intMotion.X, y1 + intMotion.Y];
        }
        
        // accumulate gradients
        float Sxx = 0.0f;
        float Syy = 0.0f;
        float Sxy = 0.0f;
        float Sxt = 0.0f;
        float Syt = 0.0f;

        // 1. Accumulate gradient products over the N x N block
        for (int y = 0; y < size-2; y++)
        for (int x = 0; x < size-2; x++)
        {
            float ix = Ix[x, y];
            float iy = Iy[x, y];
            float it = It[x, y];

            Sxx += ix * ix;
            Syy += iy * iy;
            Sxy += ix * iy;
            Sxt += ix * it;
            Syt += iy * it;
        }

        // 2. Compute the determinant of the 2x2 ATA matrix
        float det = (Sxx * Syy) - (Sxy * Sxy);

        if (det < 0.000001f)
        {
            return intEstimate;
        }
        
        float invDet = 1.0f / det;

        float deltaX = (-Syy * Sxt + Sxy * Syt) * invDet;
        float deltaY = ( Sxy * Sxt - Sxx * Syt) * invDet;

        // 5. Clamp the result: fractional offset from integer match should be within [-1.0, +1.0]
        deltaX = Math.Clamp(deltaX, -1.0f, 1.0f);
        deltaY = Math.Clamp(deltaY, -1.0f, 1.0f);

        return new EstimatedMotion
        {
            Motion = MotionVector.FromSampleOffset(intMotion.X + deltaX, intMotion.Y + deltaY, 2),
            Error = intEstimate.Error
        };

        /*float quarterPelX = MathF.Round(deltaX * 4.0f) / 4.0f;
        float quarterPelY = MathF.Round(deltaY * 4.0f) / 4.0f;

        return new EstimatedMotion {
            Motion = MotionVector.FromSampleOffset(
                Math.Clamp(intEstimate.Motion.X + quarterPelX, 0, source.Width - template.Width),
                Math.Clamp(intEstimate.Motion.Y + quarterPelY, 0, source.Height - template.Height)),
            Error = intEstimate.Error
        };*/
    }
}