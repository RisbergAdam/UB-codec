using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder.BitCoding;

public class MVCoder
{
    public void Encode(CodecConfig config, MotionVector[] input, ByteStreamWriter output)
    {
        var bits = new BitList();
        
        var centerMV = MotionVector
            .FromSampleOffset(config.ReferenceBlockPadding, config.ReferenceBlockPadding)
            .ScaleTo(2);
        
        foreach (var mv in input)
        {
            if (mv.SubPelShift != 2)
            {
                throw new Exception($"Unsupported sub-pel shift {mv.SubPelShift}");
            }
            
            EncoderLog.Trace($"Coding MV: {mv.X}, {mv.Y}");

            var cx = (mv.X - centerMV.X);
            var cy = (mv.Y - centerMV.Y);
            
            config.MVCounter.Increment(1, new ()
            {
                X = cx,
                Y = cy
            });

            if (cx == 0 && cy == 0)
            {
                bits.AddBit(0);
            } else {
                bits.AddBit(1);
                bits.WriteGR((short)cx, config.MotionVecK);
                bits.WriteGR((short)cy, config.MotionVecK);
            }
        }

        output.WriteBitArray(bits.GetArray(), small:true);
    }

    public MotionVector[] Decode(CodecConfig config, ByteStreamReader reader, int count)
    {
        var output = new MotionVector[count];
        var bits = BitList.FromArray(reader.ReadBitArray(small: true));
        
        var centerMV = MotionVector
            .FromSampleOffset(config.ReferenceBlockPadding, config.ReferenceBlockPadding)
            .ScaleTo(2);

        for (var i = 0; i < count; i++)
        {
            if (bits.ReadBit() == 0)
            {
                output[i] = new MotionVector
                {
                    X = centerMV.X,
                    Y = centerMV.Y,
                    SubPelShift = 2
                };
            } else {
                output[i] = new MotionVector
                {
                    X = bits.ReadGR(config.MotionVecK) + centerMV.X,
                    Y = bits.ReadGR(config.MotionVecK) + centerMV.Y,
                    SubPelShift = 2
                };
            }
        }
        
        return output;
    }
    
}