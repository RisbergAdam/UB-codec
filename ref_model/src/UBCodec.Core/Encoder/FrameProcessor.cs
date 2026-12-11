using System.Drawing;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder;

public class FrameProcessor(CodecConfig config)
{
    private EncoderCore _core = new(config);
    
    public byte[] EncodeFrame(PlanarImage prev, PlanarImage curr, int frameSeq)
    {
        EncoderLog.Level = config.LogLevel;
        var byteStream = new ByteStreamWriter();
        byteStream.WriteUInt16((ushort) frameSeq);
        byteStream.WriteUInt16((ushort) curr.Width);
        byteStream.WriteUInt16((ushort) curr.Height);
        config.BitsCounter.Increment(byteStream.Count*8, new ()
        {
            FrameIndex = frameSeq,
            Category = BitsCategory.FrameHeader,
        });
        
        var bitlist = new BitList();
        
        var xBlocks = curr.Width / config.BlockSize;
        var yBlocks = curr.Height / config.BlockSize;
        for (var yBlock = 0; yBlock < yBlocks; yBlock++)
        for (var xBlock = 0; xBlock < xBlocks; xBlock++)
        {
            var region = new Rectangle(
                xBlock * config.BlockSize,
                yBlock * config.BlockSize, 
                config.BlockSize,
                config.BlockSize);
            _core.LoadBlock(prev, curr, region);
            _core.Encode(bitlist, frameSeq);
        }

        byteStream.WriteBitArray(bitlist.GetArray());
        config.BitsCounter.Increment(2, new ()
        {
            FrameIndex = frameSeq,
            Category = BitsCategory.FrameHeader,
        });
        
        var bytes = byteStream.GetArray();
        
        // Console.WriteLine($"Encoded {xBlocks*yBlocks} blocks into {bytes.Length / 1024} kb");
        
        return bytes;
    }

    public (int, int, int) DecodeHeader(ByteStreamReader byteStream)
    {
        var frameSeq = (int) byteStream.ReadUInt16();
        var width = (int) byteStream.ReadUInt16();
        var height = (int) byteStream.ReadUInt16();
        return (frameSeq, width, height);
    }

    public void DecodeFrame(PlanarImage prev, PlanarImage curr, byte[] encoded)
    {
        var byteStream = new ByteStreamReader(encoded);
        var (frameSeq, width, height) = DecodeHeader(byteStream);
        
        var bits = BitList.FromArray(byteStream.ReadBitArray());
        
        var xBlocks = width / config.BlockSize;
        var yBlocks = height / config.BlockSize;
        for (var yBlock = 0; yBlock < yBlocks; yBlock++)
        for (var xBlock = 0; xBlock < xBlocks; xBlock++)
        {
            _core.Region = new Rectangle
            {
                X = xBlock * config.BlockSize,
                Y = yBlock * config.BlockSize,
                Width = config.BlockSize,
                Height = config.BlockSize
            };
            _core.Decode(bits, prev, curr, frameSeq);   
        }
    }
}