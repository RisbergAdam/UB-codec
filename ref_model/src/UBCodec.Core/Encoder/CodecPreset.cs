using Microsoft.CSharp.RuntimeBinder;

namespace UBCodec.Core.Encoder;

public class CodecPreset
{
    public int InterQuality;

    public int IntraQuality;

    public int IntraRefreshColumns = 1;

    public int GolombCoefCount;

    public int GolombCoef;

    public int GolombZeroRun;

    public int MotionVecK = 4;

    public CodecConfig Apply(CodecConfig config)
    {
        config.InterQuality = InterQuality;
        config.IntraQuality = IntraQuality;
        config.IntraRefreshColumns = IntraRefreshColumns;
        config.MotionVecK = MotionVecK;
        
        try {
            dynamic coder = config.Coder;

            coder.GolombCoefCount = GolombCoefCount;
            coder.GolombCoef = GolombCoef;
            coder.GolombZeroRun = GolombZeroRun;
        } catch (RuntimeBinderException) {}

        return config;
    }

    public static CodecPreset LowQuality = new()
    {
        GolombCoef = 8,
        GolombCoefCount = 2,
        GolombZeroRun = 1,
        InterQuality = 2,
        IntraQuality = 4,
        IntraRefreshColumns = 2,
        MotionVecK = 4,
    };
    
}