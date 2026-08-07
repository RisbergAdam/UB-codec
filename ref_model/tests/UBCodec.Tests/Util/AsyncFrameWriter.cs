using System.Collections.Concurrent;
using SkiaSharp;
using static UBCodec.Core.Utils.ImageUtils;

namespace UBCodec.Tests.Util;

public class AsyncFrameWriter
{
    private readonly BlockingCollection<(SKBitmap Bitmap, string Path)> _queue = new();
    private readonly Thread _worker;
    private Exception? _error;

    public AsyncFrameWriter()
    {
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "AsyncFrameWriter" };
        _worker.Start();
    }

    public void Enqueue(SKBitmap bitmap, string path)
    {
        _queue.Add((bitmap, path));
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