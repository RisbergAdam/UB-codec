using CommunityToolkit.HighPerformance;

namespace UBCodec.Core.Encoder.MotionEstimation;

public struct EstimatedMotion
{
    public MotionVector Motion;
    
    public float Error;
}

public interface IMotionEstimator
{
    public EstimatedMotion Estimate(Span2D<byte> source, Span2D<byte> template);
}