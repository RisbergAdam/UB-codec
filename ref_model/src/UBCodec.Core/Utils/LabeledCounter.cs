using System.Runtime.InteropServices;

namespace UBCodec.Core.Utils;

public class LabeledCounter<T> where T : notnull
{
    private readonly Dictionary<T, long> _counter = new(capacity: 65536);

    private Func<T, T>? _labelMapper;

    public Dictionary<T, long> Counter => _counter;

    public void SetLabelMapper(Func<T, T> mapper)
    {
        _labelMapper = mapper;
    }
    
    public void Increment(int count, T labels)
    {
        if (_labelMapper != null)
        {
            labels = _labelMapper(labels);
        }
        
        CollectionsMarshal.GetValueRefOrAddDefault(_counter, labels, out _) += count;
    }
}

