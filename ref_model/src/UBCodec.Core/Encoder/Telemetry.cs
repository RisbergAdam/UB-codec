using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder;

public enum BitsCategory
{
    None, FrameHeader,
    MV, Luma, Chroma1, Chroma2, BlockOverhead
}

public readonly record struct BitsLabels(
    int FrameIndex = -1,
    int BlockX = -1,
    int BlockY = -1,
    BitsCategory Category = BitsCategory.None
)
{
    public BitsLabels WithCategory(BitsCategory category) =>
        this with { Category = category };
}

public class BitsCounter : LabeledCounter<BitsLabels>;