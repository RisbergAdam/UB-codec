using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder;

public enum BitsCategory
{
    None, FrameHeader,
    Luma, Chroma1, Chroma2, BlockOverhead,
    MVVectors,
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

public readonly record struct MVLabels(
    int FrameIndex = -1,
    int X = -1,
    int Y = -1
);

public class MVCounter : LabeledCounter<MVLabels>;

public enum BlockCategory
{
    None,
    Block,
    EmptyBlock,
    ZeroMV,
    SubBlock,
    EmptySubBlock,
}

public readonly record struct BlockLabels(
    int FrameIndex = -1,
    string Channel = "",
    BlockCategory Category = BlockCategory.None
);

public class BlockCounter : LabeledCounter<BlockLabels>;