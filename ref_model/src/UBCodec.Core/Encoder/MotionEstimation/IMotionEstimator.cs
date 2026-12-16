using System.Globalization;
using CommunityToolkit.HighPerformance;

namespace UBCodec.Core.Encoder.MotionEstimation;

public struct MotionVector
{
    public float X;
    public float Y;
    public float Error;

    public override string ToString() =>  $"MotionVector({X.ToString(CultureInfo.InvariantCulture)},{Y.ToString(CultureInfo.InvariantCulture)},Error:{Error.ToString(CultureInfo.InvariantCulture)})";
    
    public static MotionVector operator +(MotionVector a, MotionVector b) => new()
    {
        X = a.X + b.X,
        Y = a.Y + b.Y
    };
    
    public static MotionVector operator -(MotionVector a, MotionVector b) => new()
    {
        X = a.X - b.X,
        Y = a.Y - b.Y
    };
};

public interface IMotionEstimator
{
    public MotionVector Estimate(Span2D<byte> source, Span2D<byte> template);
}