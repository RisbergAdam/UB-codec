using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder.BitCoding;

public class MVCoder
{
    public void Encode(CodecConfig config, MotionVector[] input, ByteStreamWriter output)
    {
        foreach (var mv in input)
        {
            if (mv.SubPelShift != 2)
            {
                throw new Exception($"Unsupported sub-pel shift {mv.SubPelShift}");
            }
            
            output.WriteInt16((short)mv.X);
            output.WriteInt16((short)mv.Y);
        }
    }

    public MotionVector[] Decode(ByteStreamReader reader, int count)
    {
        var output = new MotionVector[count];

        for (var i = 0; i < count; i++)
        {
            output[i] = new MotionVector()
            {
                X = reader.ReadInt16(),
                Y = reader.ReadInt16(),
                SubPelShift = 2
            };
        }
        
        return output;
    }
    
}