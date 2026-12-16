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
            .WithInput(Path.Join(_root, "resources", "skiing_720p_60.mp4"))
            .WithOutputFolder(_artifacts)
            .MaxFrames(60)
            // .Scale("0.5")
            /*.Crop(new Rectangle()
            {
                Width = 10 * config.BlockSize,
                Height = 5 * config.BlockSize,
            })*/
            .BlockAlign(config.BlockSize));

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
            
            // frame bits telemetry
            
            var frameBits = config.BitsCounter.Counter.Where(kv => kv.Key.FrameIndex == i).Sum(kv => kv.Value);

            var bitsBreakdown = config.BitsCounter.Counter
                .Where(kv => kv.Key.FrameIndex == i)
                .GroupBy(kv => kv.Key.Category)
                .Select(group => new
                {
                    Category = group.Key,
                    Bits = group.Sum(kv => kv.Value),
                })
                .OrderByDescending(x => x.Bits) // Sort biggest spenders first!
                .ToList();

            var breakdownStr = string.Join(", ", bitsBreakdown.Select(x => 
                $"{x.Category}: {x.Bits} ({100.0 * x.Bits / Math.Max(1, frameBits):F1}%)"));
            
            Console.WriteLine($"Frame {i,3}: {frameBits,7} bits | {breakdownStr}");
            
            // movement vectors telemetry
            
            /*var mvBreakdown = config.MVCounter.Counter
                .Where(kv => kv.Key.FrameIndex == i)
                .OrderByDescending(kv => kv.Value)
                .ToList();
            
            var mvStr = string.Join(", ", mvBreakdown.Select(x => 
                $"[{x.Key.X},{x.Key.Y}]: {x.Value}"));
            
            Console.WriteLine($"MV: {mvStr}");*/
            
            // block count telemetry

            var blocksBreakdown = config.BlockCounter.Counter
                .Where(kv => kv.Key.FrameIndex == i)
                .GroupBy(kv => $"{kv.Key.Category}-{kv.Key.Channel}")
                .Select(group => new
                {
                    Category = group.Key,
                    Count = group.Sum(kv => kv.Value),
                })
                .ToList();

            var blocksStr = string.Join(", ", blocksBreakdown.Select(x =>
                $"[{x.Category}]: {x.Count}"));
            
            Console.WriteLine($"Blocks: {blocksStr}");

            /*if (i >= 3) {
                // config.LogLevel = LogLevel.Trace;
                var fm = Distortion.CollectMetrics(frame, reconstructed, packet.Length);
                histBpp.Add(fm.Bpp);
                histPsnr.Add(fm.WeightedPsnr);
            }*/
        }

        
        
        // TestContext.Progress.WriteLine("Average frame metrics:");
        // TestContext.Progress.WriteLine($"- Avg BPP: {histBpp.Average():F3}");
        // TestContext.Progress.WriteLine($"- Avg Weighted PSNR: {histPsnr.Average():F2} dB");
        
        FlameRecorder.Current?.Save(Path.Join(_root, "flame_recording.json"));

        frameWriter.Sync();
        
        await Ffmpeg.StitchVideo(frameWriter.OutputPattern, Path.Join(_root, "encoded.mp4"));
    }
    
}