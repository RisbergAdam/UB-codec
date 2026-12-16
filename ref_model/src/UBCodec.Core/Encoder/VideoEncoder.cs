using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder;

public class VideoEncoder(CodecConfig config)
{
    private FrameProcessor _processor = new(config);
    
    public PlanarImage? Reference;
    
    private PlanarImage? _reconstructed;

    private int _frameSeq;
    
    public CodecConfig Config => config;
    
    public void Initialize(PlanarImage frame)
    {
        Reference = frame;
    }

    public byte[] Encode(PlanarImage frame)
    {
        EnsureBuffers(frame.Width, frame.Height);
        
        var packet = FlameRecorder.Scope("encode_frame", () =>
        {
            return _processor.EncodeFrame(Reference!, frame, _frameSeq);
        });

        using (FlameRecorder.Scope("reconstruct_frame"))
        {
            _processor.DecodeFrame(Reference!, _reconstructed!, packet);
        };
        
        (Reference, _reconstructed) = (_reconstructed, Reference);

        _frameSeq++;

        return packet;
    }

    public PlanarImage Decode(byte[] packet)
    {
        var reader = new ByteStreamReader(packet);
        var (_, width, height, _) = _processor.DecodeHeader(reader);
        EnsureBuffers(width, height);

        using (FlameRecorder.Scope("decode_frame"))
        {
            _processor.DecodeFrame(Reference!, _reconstructed!, packet);
        }

        (Reference, _reconstructed) = (_reconstructed, Reference);

        return Reference!;
    }

    private void EnsureBuffers(int width, int height)
    {
        if (Reference is null)
        {
            EncoderLog.Info($"{nameof(VideoEncoder)}: allocating {width}x{height} buffer");
            Reference = PlanarImage.FromSize(width, height, config.UVDownsample);
            _reconstructed = PlanarImage.FromSize(width, height, config.UVDownsample);
        }
    }
    
}