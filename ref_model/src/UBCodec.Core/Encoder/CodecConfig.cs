using UBCodec.Core.Encoder.ImageTransform;
using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Encoder.Sampling;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder;

public class CodecConfig
{
    public int InterQuality { get; set; } = 1;
    
    public int IntraQuality { get; set; } = 1;
    
    public int IntraRefreshColumns { get;  set; } = 1;
    
    public int UVDownsample { get; set; } = 2;

    public int QuantDropoff { get; set; } = 0;
    
    public int BlockSize { get; set; }
    
    public int ReferenceBlockPadding { get; set; }

    public IMotionEstimator MotionEstimator { get; set; }
    
    public ITransform8X8 DCT { get; set; }
    
    public ISampler Sampler { get; set; }
    
    public ICoder Coder { get; set; }
    
    public bool EstimateMotion { get;  set; } = true;

    public int MotionVecK { get; set; } = 4;
    
    public LogLevel LogLevel { get; set; } = LogLevel.Info;
    
    public BitsCounter BitsCounter { get; set; } = new();
    
    public MVCounter MVCounter { get; set; } = new();
    
    public BlockCounter BlockCounter { get; set; } = new();
    
    public static CodecConfig DefaultConfig() => new()
    {
        UVDownsample = 2,
        BlockSize = 16,
        ReferenceBlockPadding = 32,
        EstimateMotion = true,
        MotionEstimator = new SubPixelMotionLK
        {
            IntegerEstimator = new DiamondMotionVec2()
        },
        DCT = new ButterflyTransform(),
        Sampler = new SubpixelSampler(),
        Coder = new GolombRiceCoder()
        {
            GolombCoefCount = 4,
            GolombCoef = 4,
            GolombZeroRun = 2,
        },
        LogLevel = LogLevel.Off,
    };
}