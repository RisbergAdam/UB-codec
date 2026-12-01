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

        var data = FlameRecorder.Scope("encode_encode", () =>
            _encoder.EncodeFrame(_prev, frame, _frameSeq));
        
        using (FlameRecorder.Scope("encode_decode"))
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
        
        // var preset = highQuality;
        var preset = CodecPreset.assQuality;

        TestContext.Progress.WriteLine($"===== TEST =====");

        var config = new CodecConfig
        {
            UVDownsample = 2,
            BlockSize = 16,
            ReferenceBlockPadding = 8,
            EstimateMotion = true,
            MotionEstimator = new SubPixelMotionRef
            {
                Estimator = new DiamondMotionVec2()
            },
            DCT = new ButterflyTransform(),
            Sampler = new SubpixelSampler(),
            Coder = new GeminiRiceCoder(),
            LogLevel = LogLevel.Off,
        };

        preset.Apply(config);
        
        // var grc = (GolombRiceCoder)config.Coder;
        // TestContext.Progress.WriteLine($"- Codec: UVDownsample={config.UVDownsample} InterQuality={config.InterQuality} IntraQuality={config.IntraQuality} BlockSize={config.BlockSize} GolombM={grc.GolombM} GolombZM={grc.GolombZM} IntraRefreshColumns={config.IntraRefreshColumns} QDropOff={config.QuantDropoff}");

        var frameFiles = await Ffmpeg.SplitVideo(
            Path.Join(_root, "resources", "drone.mp4"),
            _artifacts,
            maxFrames:20,
            scaleDiv:1,
            blockSize:config.BlockSize);

        var encoder = new EncoderSide(config);
        var decoder = new DecoderSide(config, simulateFrameDrops:false);

        var frameWriter = new AsyncFrameWriter();

        var histBpp = new List<double>();
        var histPsnr = new List<double>();

        using var _ = FlameRecorder.Record();

        for (var i = 0; i < frameFiles.Length; i++)
        {
            // fr.Enabled = i > 3;
            using(FlameRecorder.Scope("frame")) {
                TestContext.Progress.WriteLine($"frame {i}/{frameFiles.Length}");
                var frame = FlameRecorder.Scope("readFrame",() => PlanarImage.FromBitmap(ReadPng(frameFiles[i]), config.UVDownsample));
                var bytes = FlameRecorder.Scope( "encode", () => encoder.Encode(frame));
                var frameOut = FlameRecorder.Scope("decode", () => decoder.Decode(bytes));

                frameWriter.Enqueue(frameOut.ToBitmap(), Path.Join(_artifacts, $"rec_{i + 1:D4}.png"));

                if (i > 10)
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
        
        await Ffmpeg.StitchVideo(Path.Join(_artifacts, "rec_%04d.png"), Path.Join(_root, "encoded.mp4"));
        
        frameWriter.Sync();
        if (frameFiles.Length < 100) {
            FlameRecorder.Current?.Save(Path.Join(_root, "frame.json"));
        }
        /*await StitchVideo("rec_%04d.png", Path.Join(_artifacts, "encoded_lossless.mp4"), lossless: true);
        await StitchVideo("frame_%04d.png", Path.Join(_artifacts, "reference_lossless.mp4"), lossless: true);

        var vmafJson = await RunVmaf(
            Path.Join(_artifacts, "reference_lossless.mp4"),
            Path.Join(_artifacts, "encoded_lossless.mp4"));
        PrintVmafSummary(vmafJson);*/
        
        // var grc = (GolombRiceCoder)config.Coder;
        
        // Console.WriteLine($"- Codec: UVDownsample={config.UVDownsample} Quality={config.InterQuality} BlockSize={config.BlockSize} GolombM={grc.GolombM} GolombZM={grc.GolombZM}");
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