using System.Collections.Concurrent;
using SkiaSharp;
using static UBCodec.Core.Utils.ImageUtils;

namespace UBCodec.Tests.Util;

public class AsyncFrameWriter
{
    private string _outputDir;
    private string _pattern;
    private BlockingCollection<(SKBitmap Bitmap, string Path)> _queue = new();
    private Thread _worker;
    
    private int _frameCounter;
    private Exception? _error;

    public AsyncFrameWriter(string outputDir, string pattern = "rec_{0:D4}.png")
    {
        _outputDir = outputDir;
        _pattern = pattern;

        Directory.CreateDirectory(_outputDir);

        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "AsyncFrameWriter" };
        _worker.Start();
    }

    public string OutputPattern => Path.Join(_outputDir, string.Format(_pattern, "%04d"));

    public void Enqueue(SKBitmap bitmap)
    {
        var index = _frameCounter++;
        var fileName = string.Format(_pattern, index);
        var fullPath = Path.Join(_outputDir, fileName);

        _queue.Add((bitmap, fullPath));
    }

    /// <summary>Signals completion, waits for all queued frames to be written, surfaces any error.</summary>
    public void Sync()
    {
        _queue.CompleteAdding();
        _worker.Join();

        if (_error is not null)
        {
            throw new InvalidOperationException("AsyncFrameWriter: one or more frames failed to write.", _error);
        }
    }

    private void WorkerLoop()
    {
        try
        {
            foreach (var (bitmap, path) in _queue.GetConsumingEnumerable())
            {
                try
                {
                    WritePng(bitmap, path);
                }
                finally
                {
                    bitmap.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            _error = ex;
        }
    }
}