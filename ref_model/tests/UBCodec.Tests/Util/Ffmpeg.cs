using CliWrap;
using System.Runtime.InteropServices;
using System.Text;
using CliWrap.Exceptions;

namespace UBCodec.Tests.Util;

public static class Ffmpeg
{
    private static readonly string _root = Path.GetFullPath(Path.Join(AppContext.BaseDirectory, "../../../../../.."));

    public static Command Run = Cli.Wrap(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? Path.Join(_root, "ffmpeg.exe")
            : "ffmpeg");

    public static Command Probe = Cli.Wrap(
        RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? Path.Join(_root, "ffprobe.exe")
            : "ffprobe");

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
    
    public static async Task<string> StitchVideo(string input, string output)
    {
        /*var codecArgs = lossless
            ? new[] { "-c:v", "libx264", "-preset", "veryslow", "-crf", "0", "-pix_fmt", "yuv444p" }
            : new[] { "-c:v", "libx264", "-crf", "18", "-pix_fmt", "yuv420p" };*/

        await StitchVideo(filter => filter
            .WithInputArgs("-framerate", "60")
            .WithInput(input)
            .WithOutputArgs("-c:v", "libx264", "-preset", "veryslow", "-crf", "0", "-pix_fmt", "yuv444p")
            .WithOutput(output));

        return output;
    }

    public static async Task StitchVideo(Action<FfmpegFilter> builder)
    {
        var filter = new FfmpegFilter();
        builder(filter);

        await Run
            .WithArguments(filter.CreateArguments(["-y"]))
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .RunLogAsync();
    }
    
}