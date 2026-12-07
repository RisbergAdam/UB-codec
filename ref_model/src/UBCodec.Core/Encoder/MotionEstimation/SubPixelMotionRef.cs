namespace UBCodec.Core.Encoder.MotionEstimation;

using System;
using CommunityToolkit.HighPerformance;
using Sampling;
using Utils;

public class SubPixelMotionRef : IMotionEstimator
{
    public IMotionEstimator IntegerEstimator { get; set; }

    private readonly SubpixelSampler _sampler = new();

    private const int SearchSteps = 4;

    public EstimatedMotion Estimate(Span2D<byte> source, Span2D<byte> template)
    {
        using var _ = FlameRecorder.Scope("Estimate_SubPixel_Ref");

        var intEstimate = IntegerEstimator.Estimate(source, template);

        int size = template.Height;
        int sourceWidth = source.Width;
        int sourceHeight = source.Height;
        
        byte[,] sourceArray = source.ToArray();

        float bestX = intEstimate.X;
        float bestY = intEstimate.Y;
        float bestError = float.MaxValue;
        
        for (int dy = -SearchSteps; dy <= SearchSteps; dy++)
        for (int dx = -SearchSteps; dx <= SearchSteps; dx++)
        {
            float candidateX = intEstimate.X + (dx * 0.25f);
            float candidateY = intEstimate.Y + (dy * 0.25f);
            
            if (candidateX < 0 || candidateY < 0 ||
                candidateX + size > sourceWidth ||
                candidateY + size > sourceHeight)
            {
                continue;
            }
            
            byte[,] candidateBlock = _sampler.Crop(sourceArray, candidateX, candidateY, size);

            float error = ComputeBlockError(candidateBlock, template, size);

            if (error < bestError)
            {
                bestError = error;
                bestX = candidateX;
                bestY = candidateY;
            }
        }

        return new EstimatedMotion
        {
            X = bestX,
            Y = bestY,
            Error = bestError
        };
    }

    private static float ComputeBlockError(byte[,] candidate, Span2D<byte> template, int size)
    {
        float totalError = 0.0f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int diff = template[x, y] - candidate[x, y];
                totalError += Math.Abs(diff);
            }
        }

        return totalError / (size * size);
    }
}