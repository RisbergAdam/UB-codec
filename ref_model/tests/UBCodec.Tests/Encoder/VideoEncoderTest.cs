using System.Drawing;
using UBCodec.Core.Encoder;
using UBCodec.Core.Utils;
using UBCodec.Tests.Util;

namespace UBCodec.Tests.Encoder;

public class VideoEncoderTest : IntegrationTest
{
    [Test]
    public async Task Test()
    {
        var config = CodecPreset.LowQuality.Apply(CodecConfig.DefaultConfig());
        
        config.LogLevel = LogLevel.Off;
        
        var encoder = new VideoEncoder(config);
        
        var files = await Ffmpeg.SplitVideo(filters => filters
            .WithInput(Path.Join(_root, "resources", "drone.mp4"))
            .WithOutput(_artifacts)
            .MaxFrames(30)
            .SkipFrames(200)
            .Crop(new Rectangle()
            {
                X = 300,
                Y = 500,
                Width = config.BlockSize * 25,
                Height = config.BlockSize * 15
            }));

        var frameReader = new AsyncFrameReader(config.UVDownsample, prefetchCount: 30);
        
        var frameWriter = new AsyncFrameWriter(_artifacts);

        using var _ = FlameRecorder.Record();
        
        var histBpp = new List<double>();
        var histPsnr = new List<double>();
        
        await foreach (var (i, frame) in frameReader.ReadAllAsync(files))
        {
            TestContext.Progress.WriteLine($"frame {i}/{files.Length}");
            
            var packet = encoder.Encode(frame);
            var reconstructed = encoder.Reference!;
            frameWriter.Enqueue(reconstructed.ToBitmap());
            
            if (i >= 3) {
                // config.LogLevel = LogLevel.Trace;
                var fm = Distortion.CollectMetrics(frame, reconstructed, packet.Length);
                histBpp.Add(fm.Bpp);
                histPsnr.Add(fm.WeightedPsnr);
            }
            
        }
        
        TestContext.Progress.WriteLine("Average frame metrics:");
        TestContext.Progress.WriteLine($"- Avg BPP: {histBpp.Average():F3}");
        TestContext.Progress.WriteLine($"- Avg Weighted PSNR: {histPsnr.Average():F2} dB");
        
        FlameRecorder.Current?.Save(Path.Join(_root, "flame_recording.json"));

        frameWriter.Sync();
        
        await Ffmpeg.StitchVideo(frameWriter.OutputPattern, Path.Join(_root, "encoded.mp4"));
    }
    
}