using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CliWrap;
using CliWrap.Buffered;
using UBCodec.Core.Encoder;
using UBCodec.Core.Utils;
using UBCodec.Tests.Util;

namespace UBCodec.Tests.Encoder;

class EncodeResult
{
    public string VideoPath { get; set; }
    
    public decimal BPP { get; set; }
}

record BenchmarkInput(string File, double DurationSeconds);

interface IBenchmarkEncoder
{
    public string Name { get; }
    
    public Task<EncodeResult> Encode(string[] inputFiles);
}

class UBBenchmark(VideoEncoder encoder) : IBenchmarkEncoder
{
    public string Name => "UBCodec";

    public async Task<EncodeResult> Encode(string[] inputFiles)
    {
        var workdir = Path.Join(Path.GetTempPath(), $"ub_{Guid.NewGuid()}");

        TestContext.Progress.WriteLine($"UBBenchmark: working in {workdir}");
     
        var frameReader = new AsyncFrameReader(encoder.Config.UVDownsample, 30);
        
        var frameWriter = new AsyncFrameWriter(workdir);

        var totalBytes = 0;

        await foreach (var (i, frame) in frameReader.ReadAllAsync(inputFiles))
        {
            TestContext.Progress.WriteLine($"frame {i}/{inputFiles.Length}");
            var bytes = encoder.Encode(frame);
            totalBytes += bytes.Length;
            frameWriter.Enqueue(encoder.Reference!.ToBitmap());
        }
        
        frameWriter.Sync();
        
        var outputFile = Path.Join(Path.GetTempPath(), $"ub_encoded_{Guid.NewGuid()}.mp4");

        TestContext.Progress.WriteLine("Encoding lossless video...");
        
        await Ffmpeg.StitchVideo(filter => filter
            .WithInputArgs("-framerate", "60")
            .WithInput(Path.Join(workdir, "rec_%04d.png"))
            .WithOutputArgs("-c:v", "libx264", "-preset", "veryslow", "-crf", "0", "-pix_fmt", "yuv444p")
            .WithOutput(outputFile));
        
        TestContext.Progress.WriteLine($"Encoded: {outputFile}");
        
        new DirectoryInfo(workdir).Delete(true);

        var frameSize = encoder.Reference!.Width * encoder.Reference!.Height;

        return new EncodeResult
        {
            VideoPath = outputFile,
            BPP = (decimal)(totalBytes * 8.0 / inputFiles.Length / frameSize)
        };
    }
}

class FfmpegBenchmark(string name, string codecArgs) : IBenchmarkEncoder
{
    public string Name => name;
    
    public async Task<EncodeResult> Encode(string[] inputFiles)
    {
        // Create ffmpeg manifest
        var manifest = Path.Join(Path.GetTempPath(), $"ub_ffmpeg_manifest_{Guid.NewGuid()}.txt");
        var frameDuration = (1.0 / 60.0).ToString("0.######", CultureInfo.InvariantCulture);

        var sb = new StringBuilder();

        foreach (var file in inputFiles.SkipLast(1))
        {
            sb.Append("file '").Append(file).AppendLine("'");
        }

        sb.Append("file '").Append(inputFiles.Last()).AppendLine("'");
        
        await File.WriteAllTextAsync(manifest, sb.ToString());
        
        // encode files to video
        var outputFile = Path.Join(Path.GetTempPath(), $"ub_ffmpeg_{Guid.NewGuid()}.mp4");
        try
        {
            await Ffmpeg.StitchVideo(filter => filter
                .WithInputArgs("-f", "concat", "-safe", "0", "-r", "60")
                .WithInput(manifest)
                .WithOutputArgs(codecArgs.Split(" "))
                .WithOutput(outputFile));
        }
        finally
        {
            File.Delete(manifest);
        }

        var probe = await Ffmpeg.Probe
            .WithArguments([
                "-v", "error", "-select_streams", "v:0",
                "-show_packets", "-count_frames",
                "-show_entries", "packet=size:stream=width,height,nb_read_frames",
                "-of", "json", outputFile
            ])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .ExecuteBufferedAsync();

        using var document = JsonDocument.Parse(probe.StandardOutput);
        var stream = document.RootElement.GetProperty("streams")[0];
        var width = stream.GetProperty("width").GetInt32();
        var height = stream.GetProperty("height").GetInt32();
        var frameCount = long.Parse(
            stream.GetProperty("nb_read_frames").GetString()!, CultureInfo.InvariantCulture);

        if (width <= 0 || height <= 0 || frameCount <= 0)
        {
            throw new InvalidDataException("Encoded video must contain frames with positive dimensions.");
        }

        var totalBytes = document.RootElement.GetProperty("packets")
            .EnumerateArray()
            .Sum(packet => long.Parse(packet.GetProperty("size").GetString()!, CultureInfo.InvariantCulture));

        return new EncodeResult
        {
            VideoPath = outputFile,
            BPP = totalBytes * 8m / ((decimal)width * height * frameCount)
        };
    }
}

[Category("Integration")]
[Explicit]
public class SoftwareEncoderIntegrationTest : IntegrationTest
{
    [Test]
    public async Task CodecComparison()
    {
        TestContext.Progress.WriteLine($"===== TEST =====");
        
        // arrange

        var config = CodecPreset.LowQuality.Apply(CodecConfig.DefaultConfig());
        
        var outputFolder = Path.Join(_artifacts, "input");

        var frameFiles = await Ffmpeg.SplitVideo(filters => filters
            .WithInput(Path.Join(_root, "resources", "skiing_720p_60.mp4"))
            .WithOutputFolder(outputFolder)
            // .Scale("0.5")
            .MaxFrames(60*10)
            // .SkipFrames(600)
            .BlockAlign(config.BlockSize));
        
        var referenceVideo = Path.Join(outputFolder, "reference.mp4");
        
        await Ffmpeg.StitchVideo(Path.Join(outputFolder, "frame_%04d.png"), referenceVideo);
        
        // act

        var benchmarkUB = new UBBenchmark(new VideoEncoder(config));

        IBenchmarkEncoder[] SUT = [
            benchmarkUB,

            // --- 1. Intra-Only Baselines (Fixed VLC / Huffman) ---
            new FfmpegBenchmark("mjpeg_q16", 
                "-c:v mjpeg -pix_fmt yuvj420p -strict -2 -q:v 16"),

            // --- 2. Old / Legacy Codecs (Fixed VLC tables, I + P frames only) ---
            // MPEG-1 (1993)
            new FfmpegBenchmark("mpeg1_ip_q20", 
                "-c:v mpeg1video -pix_fmt yuv420p -bf 0 -strict -2 -q:v 20"),

            // MPEG-2 (1995)
            new FfmpegBenchmark("mpeg2_ip_q20", 
                "-c:v mpeg2video -pix_fmt yuv420p -bf 0 -strict -2 -q:v 20"),

            // H.263+ (1998)
            new FfmpegBenchmark("h263p_ip_q14", 
                "-c:v h263p -pix_fmt yuv420p -q:v 14 -f avi"),

            // MPEG-4 Part 2 / Xvid-style (1999)
            new FfmpegBenchmark("mpeg4_ip_q16", 
                "-c:v mpeg4 -pix_fmt yuv420p -bf 0 -q:v 16"),

            // Sorenson Spark / Flash (2002)
            new FfmpegBenchmark("flv_sorenson_ip_q16", 
                "-c:v flv -pix_fmt yuv420p -q:v 16 -f avi"),

            // --- 3. H.264 CAVLC vs CABAC (2003, I + P frames only) ---
            // H.264 Baseline: CAVLC entropy coding + 4x4 DCT only
            new FfmpegBenchmark("h264_baseline_cavlc_ip_crf28", 
                "-c:v libx264 -pix_fmt yuv420p -profile:v baseline -bf 0 -crf 28 -preset medium"),

            // H.264 High Profile + CAVLC (-coder 0): CAVLC entropy coding + 8x8 DCT allowed
            new FfmpegBenchmark("h264_high_cavlc_ip_crf28", 
                "-c:v libx264 -pix_fmt yuv420p -profile:v high -coder 0 -bf 0 -crf 28 -preset medium"),

            // H.264 High Profile + CABAC (-coder 1): Arithmetic entropy coding + 8x8 DCT
            new FfmpegBenchmark("h264_high_cabac_ip_crf28", 
                "-c:v libx264 -pix_fmt yuv420p -profile:v high -coder 1 -bf 0 -crf 28 -preset medium"),

            // --- 4. Modern Codecs (Arithmetic coding, I + P frames only) ---
            // VP8 (2008)
            new FfmpegBenchmark("vp8_ip_crf30", 
                "-c:v libvpx -pix_fmt yuv420p -crf 30 -b:v 100M -auto-alt-ref 0 -f avi"),

            // H.265 / HEVC (2013)
            new FfmpegBenchmark("hevc_ip_crf32", 
                "-c:v libx265 -pix_fmt yuv420p -bf 0 -crf 32 -preset medium"),

            // VP9 (2013 - natively supported in MP4!)
            new FfmpegBenchmark("vp9_ip_crf32", 
                "-c:v libvpx-vp9 -pix_fmt yuv420p -crf 32 -b:v 0 -auto-alt-ref 0 -lag-in-frames 0 -row-mt 1"),

            // AV1 SVT (2018 - natively supported in MP4!)
            new FfmpegBenchmark("av1_svt_ip_crf50", 
                "-c:v libsvtav1 -pix_fmt yuv420p -crf 50 -preset 6 -svtav1-params pred-struct=1:lookahead=0")
        ];

        var comparator = new VideoComparator(referenceVideo);
        var sb = new StringBuilder();
        sb.AppendLine("name,bpp,psnr,ssim");
        
        
        foreach (var encoder in SUT)
        {
            TestContext.Progress.WriteLine($"Running encoder: {encoder.Name}");
            try {
                var encodeResult = await encoder.Encode(frameFiles);
                var videoStats = await comparator.Analyze(encodeResult.VideoPath);
                sb
                    .Append(encoder.Name).Append(',')
                    .Append(Format(encodeResult.BPP)).Append(',')
                    .Append(Format(videoStats.PSNR)).Append(',')
                    .Append(Format(videoStats.SSIM)).AppendLine();
                await File.WriteAllTextAsync(Path.Join(_root, "comparison_report.csv"), sb.ToString());
            } catch (Exception ex) {
                TestContext.Progress.WriteLine($"Failed encoder: {encoder.Name}");
                throw;
            }
        }
    }

    private static string Format(decimal value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    [Test]
    public async Task Benchmark()
    {
        BenchmarkInput[] inputs = [
            new("skiing_720p_60.mp4", 4),
            new("drone3_720p_60.mp4", 4),
            new("drone9_720p_60.mp4", 4),
            new("drone10_720p_60.mp4", 4),
        ];

        var config = CodecPreset.LowQuality.Apply(CodecConfig.DefaultConfig());

        var sb = new StringBuilder();
        sb.AppendLine("video,frames,bpp,psnr,ssim");

        foreach (var input in inputs)
        {
            var name = Path.GetFileNameWithoutExtension(input.File);
            var outputFolder = Path.Join(_artifacts, name);

            var frameFiles = await Ffmpeg.SplitVideo(filters => filters
                .WithInput(Path.Join(_root, "resources", input.File))
                .WithOutputFolder(outputFolder)
                .MaxFrames((int)Math.Round(input.DurationSeconds * 60))
                .Scale("0.5")
                .BlockAlign(config.BlockSize));

            var referenceVideo = Path.Join(outputFolder, "reference.mp4");
            await Ffmpeg.StitchVideo(Path.Join(outputFolder, "frame_%04d.png"), referenceVideo);

            TestContext.Progress.WriteLine($"Benchmarking {name} ({frameFiles.Length} frames)");

            var encoder = new UBBenchmark(new VideoEncoder(config));
            var encodeResult = await encoder.Encode(frameFiles);
            var videoStats = await new VideoComparator(referenceVideo).Analyze(encodeResult.VideoPath);

            sb
                .Append(name).Append(',')
                .Append(frameFiles.Length).Append(',')
                .Append(Format(encodeResult.BPP)).Append(',')
                .Append(Format(videoStats.PSNR)).Append(',')
                .Append(Format(videoStats.SSIM)).AppendLine();
            
            await File.WriteAllTextAsync(Path.Join(_root, "benchmark_report.csv"), sb.ToString());
        }
    }
}