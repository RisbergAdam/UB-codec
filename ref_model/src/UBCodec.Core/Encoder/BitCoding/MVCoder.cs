using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder.BitCoding;

public class MVCoder
{
    public void Encode(CodecConfig config, MotionVector[] input, BitList output)
    {
        var xPrev = config.ReferenceBlockPadding << 2;
        var yPrev = config.ReferenceBlockPadding << 2;

        EncoderLog.TraceInline($"Coding MVs: ");
        output.GetSegmentBits();

        foreach (var mv in input)
        {
            if (mv.SubPelShift != 2)
            {
                throw new Exception($"Unsupported sub-pel shift {mv.SubPelShift}");
            }

            config.MVCounter.Increment(1, new ()
            {
                X = mv.X,
                Y = mv.Y
            });

            var xc = (short)(mv.X - xPrev);
            var yc = (short)(mv.Y - yPrev);

            EncoderLog.TraceInline($"(orig: {mv.X}:{mv.Y}, diff: {xc}:{yc}),");

            output.WriteEG(xc);
            output.WriteEG(yc);

            xPrev = mv.X;
            yPrev = mv.Y;

            config.BitsCounter.Increment(output.GetSegmentBits(), new ()
            {
                Category = BitsCategory.MVVectors,
            });
        }

        EncoderLog.Trace("");
    }

    public MotionVector[] Decode(CodecConfig config, BitList bits, int count)
    {
        var output = new MotionVector[count];

        var xPrev = config.ReferenceBlockPadding << 2;
        var yPrev = config.ReferenceBlockPadding << 2;

        for (var i = 0; i < count; i++)
        {
            var x = bits.ReadEG() + xPrev;
            var y = bits.ReadEG() + yPrev;

            output[i] = new MotionVector
            {
                X = x,
                Y = y,
                SubPelShift = 2
            };

            xPrev = x;
            yPrev = y;
        }

        return output;
    }
}