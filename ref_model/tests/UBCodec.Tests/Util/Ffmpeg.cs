using System.Drawing;
using CliWrap;
using System.Runtime.InteropServices;
using System.Text;
using CliWrap.Exceptions;
using SkiaSharp;

namespace UBCodec.Tests.Util;

public class FfmpegFilter
{
    private List<string> _vf = new();

    private string _input = "";

    private int _count = 0;
    
    public string OutputFolder = "";
    
    public string OutputPattern = "";

    public List<string> CreateArguments(List<string> arguments)
    {
        if (_input != "")
        {
            arguments.AddRange(["-i", _input]);
        }
        
        if (_vf.Count != 0)
        {
            arguments.AddRange(["-vf", string.Join(",", _vf)]);
        }
        
        if (_count > 0)
        {
            arguments.AddRange(["-vframes", _count.ToString()]);
        }

        if (OutputFolder != "")
        {
            arguments.Add(Path.Join(OutputFolder, string.Format(OutputPattern, "%04d")));
        }

        return arguments;
    }
    
    public FfmpegFilter Scale(string scale)
    {
        _vf.Add($"scale=iw*{scale}:ih*{scale}");
        return this;
    }

    public FfmpegFilter SelectFrame(int index)
    {
        _vf.Add($"select=eq(n\\,{index})");
        _count = index;
        return this;
    }

    public FfmpegFilter SkipFrames(int count)
    {
        _vf.Add($"select='gte(n,{count})'");
        return this;
    }

    public FfmpegFilter MaxFrames(int max)
    {
        _count = max;
        return this;
    }

    public FfmpegFilter Crop(Rectangle rect)
    {
        _vf.Add($"crop={rect.Width}:{rect.Height}:{rect.X}:{rect.Y}");
        return this;
    }

    public FfmpegFilter BlockAlign(int blockSize)
    {
        _vf.Add($"crop=iw-mod(iw\\,{blockSize}):ih-mod(ih\\,{blockSize}):0:0");
        return this;
    }
    
    public FfmpegFilter WithInput(string input)
    {
        _input = input;
        return this;
    }

    public FfmpegFilter WithOutput(string folder, string pattern = "frame_{0}.png")
    {
        OutputFolder = folder;
        OutputPattern = pattern;
        return this;
    }
}

public static class Ffmpeg
{
    private static readonly string _root = Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "../../../../../.."));

    public static Command Run = Cli.Wrap(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? Path.Join(_root, "ffmpeg.exe")
            : "ffmpeg");

    public async static Task RunLogAsync(this Command command)
    {
        var stdErr = new StringBuilder();

        try
        {
            Console.WriteLine($"running: ffmpeg {command.Arguments}");
            await command
                .WithStandardErrorPipe(PipeTarget.ToStringBuilder(stdErr))
                .ExecuteAsync();
        }
        catch (CommandExecutionException ex)
        {
            Console.Error.WriteLine($"ffmpeg failed (exit code {ex.ExitCode}):");
            Console.Error.WriteLine(stdErr.ToString());
            throw;
        }
    }
    
    public static async Task<string> ExtractFrameAsync(string videoPath, int frameIndex, string outputPath)
    {
        await Run
            .WithArguments([
                "-y", "-i", videoPath,
                "-vf", $"select=eq(n\\,{frameIndex})",
                "-vframes", "1",
                outputPath
            ])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .RunLogAsync();

        return outputPath;
    }

    public static async Task<string[]> SplitVideo(Action<FfmpegFilter> builder)
    {
        var filter = new FfmpegFilter();
        builder(filter);
        
        await Run
            .WithArguments(filter.CreateArguments(["-y"]))
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .RunLogAsync();
        
        return Directory
            .GetFiles(filter.OutputFolder, string.Format(filter.OutputPattern, "*"))
            .OrderBy(f => f)
            .ToArray();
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