namespace UBCodec.Core.Encoder.MotionEstimation;

public struct MotionVector
{
    public int X { get; set; }
    
    public int Y { get; set; }
    
    public int SubPelShift { get; init; }
    
    public (float, float) ToSampleOffset()
    {
        float scale = 1 << SubPelShift;
        return (X / scale, Y / scale);
    }
    
    public static MotionVector FromSampleOffset(float x, float y, int subPelShift = 0)
    {
        float scale = 1 << subPelShift;
        return new MotionVector
        {
            X = (int)MathF.Round(x * scale),
            Y = (int)MathF.Round(y * scale),
            SubPelShift = subPelShift
        };
    }
    
    public MotionVector ScaleTo(int targetShift)
    {
        var deltaShift = targetShift - SubPelShift;

        if (deltaShift == 0) return this;
        
        if (deltaShift > 0)
        {
            return new MotionVector
            {
                X = X << deltaShift,
                Y = Y << deltaShift,
                SubPelShift = targetShift
            };
        }

        var downShift = -deltaShift;
        var half = 1 << (downShift - 1);

        return new MotionVector
        {
            X = (X + half) >> downShift,
            Y = (Y + half) >> downShift,
            SubPelShift = targetShift
        };
    }
}