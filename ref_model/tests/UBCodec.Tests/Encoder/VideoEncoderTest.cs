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
        var config = CodecConfig.DefaultConfig;
        config.Coder = new GolombRiceCoder();
        CodecPreset.LowQuality.Apply(config);
        
        config.LogLevel = LogLevel.Trace;
        
        var encoder = new VideoEncoder(config);
        
        var files = await Ffmpeg.SplitVideo(filters => filters
            .WithInput(Path.Join(_root, "resources", "drone.mp4"))
            .WithOutput(_artifacts)
            .MaxFrames(20)
            .Crop(new Rectangle()
            {
                X = 900,
                Y = 450,
                Width = config.BlockSize * 25,
                Height = config.BlockSize * 15
            }));

        var frameReader = new AsyncFrameReader(config.UVDownsample, prefetchCount: 30);
        
        var frameWriter = new AsyncFrameWriter(_artifacts);

        using var _ = FlameRecorder.Record();
        
        await foreach (var (i, frame) in frameReader.ReadAllAsync(files))
        {
            TestContext.Progress.WriteLine($"frame {i}/{files.Length}");
            encoder.Encode(frame);
            frameWriter.Enqueue(encoder.Reference!.ToBitmap());
        }
        
        FlameRecorder.Current?.Save(Path.Join(_root, "flame_recording.json"));

        frameWriter.Sync();
        
        await Ffmpeg.StitchVideo(frameWriter.OutputPattern, Path.Join(_root, "encoded.mp4"));
    }
    
}