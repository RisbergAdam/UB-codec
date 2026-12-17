using System.Collections;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder;

public interface ICoder
{
    
    public void Encode(CodecConfig config, DataRegion<int> input, BitList output);
    
    public void Decode(CodecConfig config, BitList input, DataRegion<int> output);
}