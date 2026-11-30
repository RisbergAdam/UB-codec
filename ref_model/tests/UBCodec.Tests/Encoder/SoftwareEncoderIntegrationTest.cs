using CliWrap;
using UBCodec.Core.Encoder;
using UBCodec.Core.Encoder.ImageTransform;
using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Encoder.Sampling;
using UBCodec.Core.Utils;
using UBCodec.Tests.Util;
using static UBCodec.Core.Utils.ImageUtils;

namespace UBCodec.Tests.Encoder;

class EncoderSide(CodecConfig config)
{
    private SoftwareEncoder _encoder = new(config);

    public PlanarImage? _prev;
    
    private PlanarImage? _frameDecoded;

    private int _frameSeq = 0;

    public EncoderSide Initialize(PlanarImage frame)
    {
        _prev = frame;
        return this;
    }

    public (int, int) BufferSize()
    {
        return (_prev.Width, _prev.Height);
    }

    public byte[] Encode(PlanarImage frame)
    {
        _prev ??= PlanarImage.FromSize(frame.Width, frame.Height, _encoder.Config.UVDownsample);
        _frameDecoded ??= PlanarImage.FromSize(frame.Width, frame.Height, _encoder.Config.UVDownsample);

        var data = config.FlameRecorder.Scope("encode_encode", () =>
            _encoder.EncodeFrame(_prev, frame, _frameSeq));
        
        using (config.FlameRecorder.Scope("encode_decode"))
        {
            _encoder.DecodeFrame(_prev, _frameDecoded, data);
        }
        
        (_frameDecoded, _prev) = (_prev, _frameDecoded);
        _frameSeq++;

        return data;
    }
}

class DecoderSide(CodecConfig config, bool simulateFrameDrops = false)
{
    private SoftwareEncoder _encoder = new(config);
    
    private PlanarImage? _prev;
    
    private PlanarImage? _frameDecoded;

    public DecoderSide Initialize(PlanarImage frame)
    {
        _prev = frame;
        return this;
    }

    public PlanarImage Decode(byte[] payload)
    {
        var (frameSeq, width, height) = _encoder.DecodeHeader(new ByteStreamReader(payload));
        
        _prev ??= PlanarImage.FromSize(width, height, _encoder.Config.UVDownsample);
        _frameDecoded ??= PlanarImage.FromSize(width, height, _encoder.Config.UVDownsample);

        if (simulateFrameDrops && frameSeq % 7 == 0)
        {
            // Simulate frame drop
        }
        else
        {
            _encoder.DecodeFrame(_prev, _frameDecoded, payload);
            (_frameDecoded, _prev) = (_prev, _frameDecoded);   
        }

        return _prev;
    }
}

[Category("Integration")]
[Explicit]
public class SoftwareEncoderIntegrationTest
{
    private static string _root = Path.GetFullPath("../../../../..");

    private static string _artifacts = Path.Join(_root, "artifacts", "integration_test");

    [SetUp]
    public void SetUp()
    {
        if (Directory.Exists(_artifacts))
        {
            Directory.Delete(_artifacts, true);
        }
        
        Directory.CreateDirectory(_artifacts);
    }

    [Test]
    public async Task SingleFrameTest()
    {        
        var config = new CodecConfig
        {
            UVDownsample = 2,
            BlockSize = 16,
            InterQuality = 2,
            ReferenceBlockPadding = 8,
            EstimateMotion = true,
            // MotionEstimator = new IntegerMotionVec(),
            MotionEstimator = new SubPixelMotionRef
            {
                Estimator = new DiamondMotionVec()
            },
            DCT = new ButterflyTransform(),
            Sampler = new SubpixelSampler(),
            Coder = new GeminiRiceCoder
            {
                GolombM = 4,
                GolombZM = 8,
            },
            LogLevel = LogLevel.Info
        };

        var frame1 = PlanarImage.FromBitmap(ImageUtils.BlockResize(ImageUtils.ReadPng(await Ffmpeg.ExtractFrameAsync(
            Path.Join(_root, "resources", "drone.mp4"), 0, 
            Path.Join(_root, "artifacts", "frame1.png"))), 32), config.UVDownsample);

        var frame2 = PlanarImage.FromBitmap(ImageUtils.BlockResize(ImageUtils.ReadPng(await Ffmpeg.ExtractFrameAsync(
            Path.Join(_root, "resources", "drone.mp4"), 1,
            Path.Join(_root, "artifacts", "frame2.png"))), 32), config.UVDownsample);

        var encoder = new EncoderSide(config).Initialize(frame1);
        var decoder = new DecoderSide(config).Initialize(frame1);
        
        var bytes = encoder.Encode(frame2);
        var decoded = decoder.Decode(bytes);

        var fm = Distortion.CollectMetrics(frame2, decoded, bytes.Length);
        fm.PrintSummary();

        WritePng(frame2.ToBitmap(), Path.Join(_root, $"output_expect.png"));
        WritePng(decoded.ToBitmap(), Path.Join(_root, $"output_actual.png"));
    }
    
    [Test]
    public async Task VideoTest()
    {
        
        /*var m = 16;
        var zm = 4;
        var qInter = 8;
        var qIntra = 16;
        var rc = 2;
        var qDrop = 3;*/
        
        // high quality - 0.9 bpp
        var m = 16;
        var zm = 4;
        var qInter = 5;
        var qIntra = 9;
        var rc = 2;
        var qDrop = 4;
        
        
        // low quality - 0.35 bpp
        /*var m = 16;
        var zm = 4;
        var qInter = 1;
        var qIntra = 5;
        var rc = 6;
        var qDrop = 4;*/

        var fr = new FlameRecorder()
        {
            Enabled = true
        };

        // restart from UVDownsample=2 InterQuality=1 IntraQuality=9 BlockSize=16 GolombM=16 GolombZM=4 IntraRefreshColumns=2 QDropOff=2
        var paramsReached = false;
        
        /*foreach (var m in new List<int>([4, 8, 16, 32]))
        foreach (var zm in new List<int>([4, 8, 16, 32]))
        foreach (var qInter in new List<int>([1,3,5]))
        foreach (var qIntra in new List<int>([1,3,5,7,9]))
        foreach (var rc in new List<int>([2,4,6]))
        foreach (var qDrop in new List<int>([2,3,4,5]))*/
        {

            /*if (qInter == 1 && qIntra == 9 && rc == 2 && qDrop == 2)
            {
                paramsReached = true;
            }

            if (!paramsReached) continue;*/

            TestContext.Progress.WriteLine($"===== TEST =====");

            var config = new CodecConfig
            {
                UVDownsample = 2,
                InterQuality = qInter,
                IntraQuality = qIntra,
                IntraRefreshColumns = rc,
                QuantDropoff = qDrop,
                BlockSize = 16,
                ReferenceBlockPadding = 8,
                EstimateMotion = true,
                MotionEstimator = new SubPixelMotionRef
                {
                    Estimator = new DiamondMotionVec2
                    {
                        Recorder = fr,
                    },
                    Recorder = fr
                },
                DCT = new ButterflyTransform(),
                // Sampler = new IntegerSampler(),
                Sampler = new SubpixelSampler(),
                // DCT = new DCTMatrix(),
                Coder = new GolombRiceCoder
                {
                    GolombM = m,
                    GolombZM = zm,
                    Recorder = fr
                },
                LogLevel = LogLevel.Info,
                FlameRecorder = fr,
            };
            
            // var grc = (GolombRiceCoder)config.Coder;
            // TestContext.Progress.WriteLine($"- Codec: UVDownsample={config.UVDownsample} InterQuality={config.InterQuality} IntraQuality={config.IntraQuality} BlockSize={config.BlockSize} GolombM={grc.GolombM} GolombZM={grc.GolombZM} IntraRefreshColumns={config.IntraRefreshColumns} QDropOff={config.QuantDropoff}");

            var frameFiles = await SplitVideo(
                Path.Join(_root, "resources", "drone.mp4"),
                maxFrames:10,
                scaleDiv:2,
                blockSize:config.BlockSize);

            var encoder = new EncoderSide(config);
            var decoder = new DecoderSide(config, simulateFrameDrops:false);

            var frameWriter = new AsyncFrameWriter();

            var histBpp = new List<double>();
            var histPsnr = new List<double>();

            for (var i = 0; i < frameFiles.Length; i++)
            {
                // fr.Enabled = i > 3;
                using(fr.Scope("frame")) {
                    TestContext.Progress.WriteLine($"frame {i}/{frameFiles.Length}");
                    var frame = fr.Scope("readFrame",() => PlanarImage.FromBitmap(ReadPng(frameFiles[i]), config.UVDownsample));
                    var bytes = fr.Scope( "encode", () => encoder.Encode(frame));
                    var frameOut = fr.Scope("decode", () => decoder.Decode(bytes));

                    frameWriter.Enqueue(frameOut.ToBitmap(), Path.Join(_artifacts, $"rec_{i + 1:D4}.png"));

                    if (i > frameFiles.Length/2)
                    {
                        var fm = Distortion.CollectMetrics(frame, frameOut, bytes.Length);
                        // fm.PrintSummary();
                        TestContext.Progress.WriteLine("Frame metrics:");
                        TestContext.Progress.WriteLine($"- BPP: {fm.Bpp:F3}");
                        TestContext.Progress.WriteLine($"- Luma PSNR: {fm.LumaPsnr:F2} dB");
                        TestContext.Progress.WriteLine($"- Weighted PSNR: {fm.WeightedPsnr:F2} dB");

                        histBpp.Add(fm.Bpp);
                        histPsnr.Add(fm.WeightedPsnr);

                        var avgBpp = histBpp.Average();
                        var avgPsnr = histPsnr.Average();

                        if (i == frameFiles.Length - 1)
                        {
                            TestContext.Progress.WriteLine("Frame metrics:");
                            TestContext.Progress.WriteLine($"- Avg BPP: {avgBpp:F3}");
                            TestContext.Progress.WriteLine($"- Avg Weighted PSNR: {avgPsnr:F2} dB");
                        }
                    }
                }
            }
            
            await StitchVideo("rec_%04d.png", Path.Join(_root, "encoded.mp4"));
            
            frameWriter.Sync();
            config.FlameRecorder.Save(Path.Join(_root, "frame.json"));
            /*await StitchVideo("rec_%04d.png", Path.Join(_artifacts, "encoded_lossless.mp4"), lossless: true);
            await StitchVideo("frame_%04d.png", Path.Join(_artifacts, "reference_lossless.mp4"), lossless: true);

            var vmafJson = await RunVmaf(
                Path.Join(_artifacts, "reference_lossless.mp4"),
                Path.Join(_artifacts, "encoded_lossless.mp4"));
            PrintVmafSummary(vmafJson);*/
            
            // var grc = (GolombRiceCoder)config.Coder;
            
            // Console.WriteLine($"- Codec: UVDownsample={config.UVDownsample} Quality={config.InterQuality} BlockSize={config.BlockSize} GolombM={grc.GolombM} GolombZM={grc.GolombZM}");
        }
    }
    
    async Task<string[]> SplitVideo(string inputVideo, int maxFrames, double scaleDiv = 1, int blockSize = 0) {
        var vf = $"fps=60,scale=iw/{scaleDiv}:ih/{scaleDiv}";
        if (blockSize > 0)
            vf += $",crop=iw-mod(iw\\,{blockSize}):ih-mod(ih\\,{blockSize}):0:0";
        await Ffmpeg.Run
            .WithArguments([
                "-y", "-i", inputVideo, "-vf", vf, "-vframes", $"{maxFrames}",
                Path.Join(_artifacts, "frame_%04d.png")
            ])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .ExecuteAsync();
        
        return Directory
            .GetFiles(_artifacts, "frame_*.png")
            .OrderBy(f => f)
            .ToArray();
    }

    async Task StitchVideo(string inputPattern, string outputVideo, bool lossless = false)
    {
        var codecArgs = lossless
            ? new[] { "-c:v", "ffv1" }
            : new[] { "-c:v", "libx264", "-crf", "18" };

        await Ffmpeg.Run
            .WithArguments(["-y", "-framerate", "60", "-i", Path.Join(_artifacts, inputPattern), ..codecArgs, "-pix_fmt", "yuv420p", outputVideo])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            // .WithStandardErrorPipe(PipeTarget.ToDelegate(Console.WriteLine))
            .ExecuteAsync();
        Console.WriteLine($"- Output: {outputVideo} ({new FileInfo(outputVideo).Length / 1024} KB)");
    }

    async Task<string> RunVmaf(string refVideo, string encVideo)
    {
        var jsonPath = Path.Join(_artifacts, "vmaf.json");
        await Ffmpeg.Run
            .WithArguments([
                "-y", "-i", encVideo, "-i", refVideo,
                "-lavfi", $"libvmaf=log_path={jsonPath}:log_fmt=json:n_threads=4",
                "-f", "null", "-"
            ])
            .WithValidation(CommandResultValidation.None)
            .ExecuteAsync();
        return jsonPath;
    }

    void PrintVmafSummary(string jsonPath)
    {
        TestContext.Out.WriteLine($"- VMAF report: {jsonPath}");
        if (!File.Exists(jsonPath)) return;
        var json = File.ReadAllText(jsonPath);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("pooled_metrics", out var metrics) &&
            metrics.TryGetProperty("vmaf", out var vmaf))
        {
            var harmonic = vmaf.GetProperty("harmonic_mean").GetDouble();
            TestContext.Out.WriteLine($"- VMAF harmonic mean: {harmonic:F2}");
        }

        if (root.TryGetProperty("frames", out var frames))
        {
            double sum = 0;
            int count = 0;
            foreach (var f in frames.EnumerateArray())
            {
                if (count++ == 0) continue; // skip frame 0
                sum += f.GetProperty("metrics").GetProperty("vmaf").GetDouble();
            }
            var mean = sum / (count - 1);
            TestContext.Out.WriteLine($"- VMAF arithmetic mean: {mean:F2}");
        }
    }
}