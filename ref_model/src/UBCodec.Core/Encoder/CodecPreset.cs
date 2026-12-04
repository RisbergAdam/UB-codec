using Microsoft.CSharp.RuntimeBinder;

namespace UBCodec.Core.Encoder;

public class CodecPreset
{
    public int InterQuality;

    public int IntraQuality;

    public int IntraRefreshColumns = 1;

    public int QuantDropoff = 0;

    public int GolombM;

    public int GolombZM;

    public CodecConfig Apply(CodecConfig config)
    {
        config.InterQuality = InterQuality;
        config.IntraQuality = IntraQuality;
        config.IntraRefreshColumns = IntraRefreshColumns;
        config.QuantDropoff = QuantDropoff;
        
        try {
            dynamic coder = config.Coder;
            coder.GolombM = GolombM;
            coder.GolombZM = GolombZM;
        } catch (RuntimeBinderException) {}

        return config;
    }
    
    public static CodecPreset PerfectQuality = new()
    {
        // 3.12 BPP, 39.57 PSNR
        GolombM = 4,
        GolombZM = 2,
        InterQuality = 16,
        IntraQuality = 10,
        IntraRefreshColumns = 2,
    };

    public static CodecPreset HighQuality = new()
    {
        // 1.58 BPP, 34.01 PSNR
        GolombM = 8,
        GolombZM = 2,
        InterQuality = 6,
        IntraQuality = 8,
        IntraRefreshColumns = 2,
    };

    public static CodecPreset LowQuality = new()
    {
        // 0.617 BPP, 29.42 PSNR
        GolombM = 8,
        GolombZM = 2,
        InterQuality = 2,
        IntraQuality = 4,
        IntraRefreshColumns = 2,
    };
        
    public static CodecPreset AssQuality = new()
    {
        // 0.290 BPP, 26.2 PSNR
        GolombM = 8,
        GolombZM = 4,
        InterQuality = 1,
        IntraQuality = 2,
        IntraRefreshColumns = 2,
    };
}