using CliWrap;
using System.Runtime.InteropServices;

namespace UBCodec.Tests.Util;

public static class Ffmpeg
{
    private static readonly string _root = Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "../../../../../.."));

    public static Command Run = Cli.Wrap(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? Path.Join(_root, "ffmpeg.exe")
            : "ffmpeg");
    
    public static async Task<string> ExtractFrameAsync(string videoPath, int frameIndex, string outputPath)
    {
        await Ffmpeg.Run
            .WithArguments([
                "-y", "-i", videoPath,
                "-vf", $"select=eq(n\\,{frameIndex})",
                "-vframes", "1",
                outputPath
            ])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .ExecuteAsync();

        return outputPath;
    }
    
    public static async Task<string[]> SplitVideo(string inputVideo, string outputFolder, int maxFrames, double scaleDiv = 1, int blockSize = 0) {
        var vf = $"fps=60,scale=iw/{scaleDiv}:ih/{scaleDiv}";
        if (blockSize > 0)
            vf += $",crop=iw-mod(iw\\,{blockSize}):ih-mod(ih\\,{blockSize}):0:0";
        await Ffmpeg.Run
            .WithArguments([
                "-y", "-i", inputVideo, "-vf", vf, "-vframes", $"{maxFrames}",
                Path.Join(outputFolder, "frame_%04d.png")
            ])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .ExecuteAsync();
        
        return Directory
            .GetFiles(outputFolder, "frame_*.png")
            .OrderBy(f => f)
            .ToArray();
    }
    
    public static async Task StitchVideo(string input, string outputVideo, bool lossless = false)
    {
        var codecArgs = lossless
            ? new[] { "-c:v", "ffv1" }
            : new[] { "-c:v", "libx264", "-crf", "18" };

        await Ffmpeg.Run
            .WithArguments(["-y", "-framerate", "60", "-i", input, ..codecArgs, "-pix_fmt", "yuv420p", outputVideo])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            // .WithStandardErrorPipe(PipeTarget.ToDelegate(Console.WriteLine))
            .ExecuteAsync();
        Console.WriteLine($"- Output: {outputVideo} ({new FileInfo(outputVideo).Length / 1024} KB)");
    }
    
}