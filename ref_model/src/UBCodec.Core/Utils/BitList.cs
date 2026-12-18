using System.Collections;

namespace UBCodec.Core.Utils;

public class BitList
{
    private BitArray _array = new(1);

    private int _bitsUsed = 0;

    private int _bitsRead = 0;

    private int _bitsSegment = 0;

    public static BitList FromArray(BitArray array)
    {
        var result = new BitList();
        result._array = array;
        result._bitsUsed = array.Length * 8;
        return result;
    }

    public BitArray GetArray()
    {
        var output = new BitArray(_array);
        output.Length = _bitsUsed;
        return output;
    }
    
    public int Count => _bitsUsed;

    public int GetSegmentBits()
    {
        var count = _bitsUsed - _bitsSegment;
        _bitsSegment = _bitsUsed;
        return count;
    }
    
    // write api

    public void AddBit(int v)
    {
        _EnsureCapacity(1);
        _array.Set(_bitsUsed, v != 0);
        _bitsUsed += 1;
    }

    public void AddBits(BitArray bits)
    {
        _EnsureCapacity(bits.Count);
        for (int ix = 0; ix < bits.Count; ix++)
        {
            _array.Set(_bitsUsed + ix, bits.Get(ix));
        }
        _bitsUsed += bits.Count;
    }

    public void AddInt(int bits, int value)
    {
        for (int i = 0; i < bits; i++)
        {
            AddBit(value & (1 << i));   
        }
    }
    
    /**
     * Write unsigned golomb rice
     */
    public void WriteUGR(int value, int K)
    {
        int Q = value >> K;
        int R = value & ((1 << K) - 1);
        
        for (int i = 0; i < Q; i++) AddBit(1);
        AddBit(0); // delimiter

        // remainder in K bits, MSB-first
        for (int i = K - 1; i >= 0; i--)
            AddBit((R & (1 << i)) != 0 ? 1 : 0);
    }
    
    /**
     * Write signed golomb rice
     */
    public void WriteGR(int value, int K)
    {
        // Signed → unsigned mapping:  0→0, +1→2, −1→1, +2→4, −2→3, …
        int abs = value >= 0 ? value : -value;
        int mapped = value >= 0 ? (abs * 2) : (abs * 2 - 1);

        WriteUGR(mapped, K);
    }
    
    /**
     * Write unsigned exponential-Golomb
     */
    public void WriteUEG(int value)
    {
        int shifted = value + 1;
        int numBits = 31 - int.LeadingZeroCount(shifted);

        for (int i = 0; i < numBits; i++) AddBit(0);
        for (int i = numBits; i >= 0; i--)
            AddBit((shifted >> i) & 1);
    }

    /**
     * Write signed exponential-Golomb
     * Mapping: 0→0, 1→1, −1→2, 2→3, −2→4, …
     */
    public void WriteEG(int value)
    {
        int mapped = value <= 0 ? -2 * value : 2 * value - 1;
        WriteUEG(mapped);
    }

    // read api

    public int ReadBit()
    {
        var v = _array[_bitsRead];
        _bitsRead++;
        return v ? 1 : 0;
    }
    
    public int ReadUGR(int K)
    {
        int Q = 0;
        while (ReadBit() == 1)
            Q++;

        int R = 0;
        for (int i = K - 1; i >= 0; i--)
        {
            if (ReadBit() == 1)
                R |= (1 << i);
        }

        return (Q << K) | R;
    }

    public int ReadGR(int K)
    {
        var mapped = ReadUGR(K);
        if ((mapped & 1) == 0)
            return mapped >> 1;
        else
            return -((mapped + 1) >> 1);
    }

    public int ReadUEG()
    {
        int numBits = 0;
        while (ReadBit() == 0)
            numBits++;

        int shifted = 1;
        for (int i = 0; i < numBits; i++)
            shifted = (shifted << 1) | ReadBit();

        return shifted - 1;
    }

    public int ReadEG()
    {
        int mapped = ReadUEG();
        return (mapped & 1) == 0 ? -(mapped >> 1) : (mapped + 1) >> 1;
    }

    private void _EnsureCapacity(int count)
    {
        while (_bitsUsed + count > _array.Length) _array.Length *= 2;
    }
}