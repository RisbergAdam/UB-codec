using System.Globalization;
using System.Text;
using UBCodec.Core.Encoder;
using UBCodec.Core.Encoder.BitCoding;
using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Utils;
using UBCodec.Tests.Util;

namespace UBCodec.Tests.Encoder;

abstract class ParameterSweeper<T>(string name, T[] values)
{
    public string ParameterName = name;

    public T[] ParameterValues = values;
    
    public abstract void ApplyValue(CodecConfig config, T value);

}

// golomb rice sweepers

abstract class CoderSweeper<T>(string name, T[] values) : ParameterSweeper<T>(name, values)
{
    public override void ApplyValue(CodecConfig config, T value)
    {
        if (config.Coder is GolombRiceCoder coder)
            ApplyValue(coder, value);
    }
    
    public abstract void ApplyValue(GolombRiceCoder coder, T value);
}

class GolombCoefSweeper(int[] values) : CoderSweeper<int>("GolombCoef", values)
{
    public override void ApplyValue(GolombRiceCoder coder, int value) => coder.GolombCoef = value;
}

class GolombCoefCountSweeper(int[] values) : CoderSweeper<int>("GolombCoefCount", values)
{
    public override void ApplyValue(GolombRiceCoder coder, int value) => coder.GolombCoefCount = value;
}

class GolombZeroRunSweeper(int[] values) : CoderSweeper<int>("GolombZeroRun", values)
{
    public override void ApplyValue(GolombRiceCoder coder, int value) => coder.GolombZeroRun = value;
}

// config sweepers

class MotionVecKSweeper(int[] values) : ParameterSweeper<int>("MotionVecK", values)
{
    public override void ApplyValue(CodecConfig config, int value) => config.MotionVecK = value;
}

class DiamondSearchLambdaSweeper(int[] values) : ParameterSweeper<int>("DiamondSearchLambda", values)
{
    public override void ApplyValue(CodecConfig config, int value)
    {
        if (config.MotionEstimator is SubPixelMotionLK me1)
        {
            if (me1.IntegerEstimator is DiamondMotionVec2 me2)
            {
                me2.Lambda = value;
            }
        }
    }
}


[Category("Integration")]
[Explicit]
public class ParameterTuningTest : IntegrationTest
{
    [Test]
    public async Task ParameterSweep()
    {
        var frameFiles = await Ffmpeg.SplitVideo(filters => filters
            .WithInput(Path.Join(_root, "resources", "drone10_720p_60.mp4"))
            .WithOutputFolder(_artifacts)
            .MaxFrames(60*4)
            .Scale("0.5")
            .BlockAlign(CodecConfig.DefaultConfig().BlockSize));

        var sb = new StringBuilder();

        // var sweeper = new GolombCoefSweeper([2, 4, 8, 16]);
        // var sweeper = new GolombCoefCountSweeper([1, 2, 4, 8]);
        // var sweeper = new GolombZeroRunSweeper([1, 2, 4, 8]);

        var sweeper = new MotionVecKSweeper([1, 2, 3, 4, 5, 8]);
        // var sweeper = new DiamondSearchLambdaSweeper([4, 8, 16, 32, 64, 128]);
        
        sb.AppendLine($"{sweeper.ParameterName},bpp,psnr");

        foreach (var param in sweeper.ParameterValues)
        {
            var config = CodecPreset.LowQuality.Apply(CodecConfig.DefaultConfig());
            config.LogLevel = LogLevel.Off;
            sweeper.ApplyValue(config, param);

            var encoder = new VideoEncoder(config);
            var frameReader = new AsyncFrameReader(config.UVDownsample, prefetchCount: 30);

            var totalBytes = 0;
            var psnrSum = 0.0;
            var frames = 0;

            await foreach (var (_, frame) in frameReader.ReadAllAsync(frameFiles))
            {
                totalBytes += encoder.Encode(frame).Length;
                psnrSum += Distortion.CollectMetrics(frame, encoder.Reference!, 0).WeightedPsnr;
                frames++;
            }

            var bpp = totalBytes * 8.0 / frames / (encoder.Reference!.Width * encoder.Reference!.Height);
            var psnr = psnrSum / frames;

            TestContext.Progress.WriteLine($"{sweeper.ParameterName}: {param}, {bpp:F4} bpp, {psnr:F2} dB");

            sb
                .Append(param).Append(',')
                .Append(bpp.ToString("0.######", CultureInfo.InvariantCulture)).Append(',')
                .Append(psnr.ToString("0.######", CultureInfo.InvariantCulture)).AppendLine();
        }

        await File.WriteAllTextAsync(Path.Join(_root, "tuning_report.csv"), sb.ToString());
    }
}
