using System.Globalization;
using System.Text.RegularExpressions;
using CliWrap;
using CliWrap.Buffered;

namespace UBCodec.Tests.Util;

public class VideoStats
{
    /*
     * 40+: lossless
     * 30-40: high quality
     * 25-30: degraded
     * < 25: poor
     */
    public decimal PSNR { get; set; }
    
    /*
     * 0.99 - 1: lossless
     * 0.95 - 0.99: high quality
     * 0.90 – 0.95: acceptable
     * 0.80 – 0.90: degraded
     * < 0.80: poor
     */
    public decimal SSIM { get; set; }
}

public class VideoComparator(string referenceVideo)
{
    public async Task<VideoStats> Analyze(string compareVideo)
    {
        var stats = new VideoStats();
        
        var output = await Ffmpeg.Run
            .WithArguments([
                "-i", compareVideo, "-i", referenceVideo,
                "-lavfi", "[0:v]format=yuv420p,split=2[enc1][enc2];[1:v]format=yuv420p,split=2[ref1][ref2];[enc1][ref1]psnr;[enc2][ref2]ssim",
                "-f", "null", "-"
            ])
            .WithValidation(CommandResultValidation.ZeroExitCode)
            .ExecuteBufferedAsync();
        
        var psnrMatch = Regex.Match(output.StandardError, @"\baverage:(?<avg>[-+]?\d+(?:\.\d+)?|inf)\b", RegexOptions.IgnoreCase);
        
        if (psnrMatch.Success)
        {
            var avgPsnr = psnrMatch.Groups["avg"].Value;
            stats.PSNR = decimal.Parse(avgPsnr, CultureInfo.InvariantCulture);
        }
        
        var ssimMatch = Regex.Match(output.StandardError, @"\bSSIM\b.*\bAll:(?<all>[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase);
        
        if (ssimMatch.Success)
        {
            var ssim = ssimMatch.Groups["all"].Value;
            stats.SSIM = decimal.Parse(ssim, CultureInfo.InvariantCulture);
        }

        return stats;
    }
    
    /*public override string ToString()
    {
        return string.Join("\n", [
            "--- Video stats ---",
            $"- target file: {TargetFile}",
            $"- input file: {InputFile}",
            $"- PSNR: {PSNR}",
            $"- SSIM: {SSIM}",
            $"- BPP: {BPP}"
        ]);
    }*/
}