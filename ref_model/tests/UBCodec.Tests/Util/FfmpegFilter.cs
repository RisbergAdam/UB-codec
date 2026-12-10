using System.Drawing;

namespace UBCodec.Tests.Util;

public class FfmpegFilter
{
    private List<string> _vf = new();
    
    private List<string> _inArgs = new();

    private List<string> _outArgs = new();

    private string _input = "";

    private int _count = 0;
    
    public string OutputFolder = "";
    
    public string OutputPattern = "";

    private string _output = "";

    public string OutputPath => _output;

    public List<string> CreateArguments(List<string> arguments)
    {
            arguments.AddRange(_inArgs);
        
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
        
        arguments.AddRange(_outArgs);

        if (OutputFolder != "")
        {
            arguments.Add(Path.Join(OutputFolder, string.Format(OutputPattern, "%04d")));
        }
        else if (_output != "")
        {
            arguments.Add(_output);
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

    public FfmpegFilter WithOutputArgs(params string[] arguments)
    {
        _outArgs.AddRange(arguments);
        return this;
    }

    public FfmpegFilter WithInputArgs(params string[] arguments)
    {
        _inArgs.AddRange(arguments);
        return this;
    }
    
    public FfmpegFilter WithOutput(string output)
    {
        _output = output;
        return this;
    }

    public FfmpegFilter WithOutputFolder(string folder, string pattern = "frame_{0}.png")
    {
        OutputFolder = folder;
        OutputPattern = pattern;

        var di = new DirectoryInfo(folder);
        if (!di.Exists)
        {
            di.Create();
        }
        
        return this;
    }
}