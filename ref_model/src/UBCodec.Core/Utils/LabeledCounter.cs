using System.Runtime.InteropServices;

namespace UBCodec.Core.Utils;

public class LabeledCounter<T> where T : notnull
{
    private readonly Dictionary<T, long> _counter = new(capacity: 65536);

    public Dictionary<T, long> Counter => _counter;
    
    public void Increment(int count, T labels)
    {
        CollectionsMarshal.GetValueRefOrAddDefault(_counter, labels, out _) += count;
    }
    
}

