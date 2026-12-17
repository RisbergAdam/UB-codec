using UBCodec.Core.Encoder;
using UBCodec.Core.Encoder.BitCoding;
using UBCodec.Core.Encoder.ImageTransform;
using UBCodec.Core.Utils;
using static UBCodec.Core.Utils.EncoderLog;
using static UBCodec.Core.Utils.ImageUtils;

Main(); return;

void Main()
{
    var config = new CodecConfig
    {
        BlockSize = 16,
        ReferenceBlockPadding = 4,
        EstimateMotion = false,
        DCT = new DCTMatrix(),
        Coder = new GeminiRiceCoder
        {
            GolombM = 32
        },
    };
    
    var encoder = new FrameProcessor(config);
    
    string GetFramePath(int index, int padding = 0)
    {
        const string framePattern = "../../../resources/input_cars/frame_{}.png";
        return framePattern.Replace("{}", index.ToString().PadLeft(padding, '0'));
    }
    
    var accFrame = BlockResize(ReadPng(GetFramePath(1)), config.BlockSize);
    var accBuffer = PlanarImage.FromBitmap(accFrame, 2);

    for (var i = 2; i < 2; i++)
    {
        TimeExec("iteration", () =>
        {
            Info($"Encoding frame {i}...");
            var currFrame = TimeExec("Read frame", () =>
            {
                return BlockResize(ReadPng(GetFramePath(i)), config.BlockSize);
            });

            var currBuffer = PlanarImage.FromBitmap(currFrame, 2);
            var encoded = TimeExec("encode", () => encoder.EncodeFrame(accBuffer, currBuffer, i));
            var frameRecBuffer = PlanarImage.FromSize(currBuffer.Width, currBuffer.Height, 2);
            TimeExec("decode", () =>
            {
                encoder.DecodeFrame(accBuffer, frameRecBuffer, encoded);
                return 0;
            });

            TimeExec("write", () =>
            {
                WritePng(frameRecBuffer.ToBitmap(), "../../../artifacts/rec_" + i + ".png");
                return 0;
            });
            
            accBuffer = frameRecBuffer;
            return 0;
        });
    }

    Info("Done!");
}