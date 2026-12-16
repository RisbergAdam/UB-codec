using System.Collections;

namespace UBCodec.Core.Utils;

public class ByteStreamReader(byte[] _array)
{
    private int _ix = 0;
    
    public byte ReadUInt8()
    {
        var value = _array[_ix];
        _ix += 1;
        return value;
    }

    public ushort ReadUInt16()
    {
        var value = _array[_ix] | (_array[_ix + 1] << 8);
        _ix += 2;
        return (ushort) value;
    }

    public short ReadInt16() => unchecked((short)ReadUInt16());

    public uint ReadUInt32()
    {
        var value = _array[_ix] | (_array[_ix + 1] << 8) | (_array[_ix + 2] << 16) | (_array[_ix + 3] << 24);
        _ix += 4;
        return (uint) value;
    }

    public BitArray ReadBitArray(bool small = false)
    {
        var byteCount = small ? ReadUInt8() : (int)ReadUInt32();
        var bytes = _array.AsSpan().Slice(_ix, byteCount).ToArray();
        var value = new BitArray(bytes);
        _ix += byteCount;
        return value;
    }
}