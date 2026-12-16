namespace UBCodec.Core.Encoder;

using UBCodec.Core.Utils;
using static UBCodec.Core.Utils.EncoderLog;

public class GolombRiceCoder : ICoder
{
    public int GolombCoefCount { get; set; } = 4; // GR parameter for coefficient values
    public int GolombCoef { get; set; } = 8; // GR parameter for coefficient values
    public int GolombZeroRun { get; set; } = 2; // GR parameter for zero-run lengths

    private static readonly (int x, int y)[] ZigZag8x8 =
    [
        (0,0), (1,0), (0,1), (0,2), (1,1), (2,0), (3,0), (2,1),
        (1,2), (0,3), (0,4), (1,3), (2,2), (3,1), (4,0), (5,0),
        (4,1), (3,2), (2,3), (1,4), (0,5), (0,6), (1,5), (2,4),
        (3,3), (4,2), (5,1), (6,0), (7,0), (6,1), (5,2), (4,3),
        (3,4), (2,5), (1,6), (0,7), (1,7), (2,6), (3,5), (4,4),
        (5,3), (6,2), (7,1), (7,2), (6,3), (5,4), (4,5), (3,6),
        (2,7), (3,7), (4,6), (5,5), (6,4), (7,3), (7,4), (6,5),
        (5,6), (4,7), (5,7), (6,6), (7,5), (7,6), (6,7), (7,7)
    ];

    public void Encode(CodecConfig config, DataRegion<int> input, BitList output)
    {
        using var _ = FlameRecorder.Scope();
        
        config.BlockCounter.Increment(1, new() { Category = BlockCategory.Block });
        
        var emptySubBlocks = 0;
        var totalSubBlocks = (input.Height / 8) * (input.Width / 8);

        var subBlockTuples = new List<List<(int, int)>>();
        
        for (int yb = 0; yb < input.Height / 8; yb++)
        for (int xb = 0; xb < input.Width / 8; xb++)
        {
            Trace($"Encode block {xb}, {yb}");
            
            int ix = 0;
            var flat = new int[8*8];
            var tuples = new List<(int, int)>();
            int zeroes = 0;
            
            foreach (var (x, y) in ZigZag8x8)
            {
                flat[ix++] = input.Data[xb * 8 + x, yb * 8 + y];
            }
            
            foreach (int coef in flat)
            {
                if (coef == 0)
                {
                    zeroes++;
                }
                else
                {
                    TraceInline($"({zeroes}, {coef}) ");
                    tuples.Add((zeroes, coef));
                    zeroes = 0;
                }
            }
            
            TraceInline($"count: {tuples.Count} ");
            
            subBlockTuples.Add(tuples);

            if (tuples.Count == 0)
            {
                emptySubBlocks++;
            }
        }

        if (subBlockTuples.All(tuples => tuples.Count == 0))
        {
            output.AddBit(0);
        }
        else
        {
            output.AddBit(1);
            foreach (var tuples in subBlockTuples)
            {
                EncodeTuples(tuples, output);
            }
        }
        
        // telemetry
        
        config.BlockCounter.Increment(totalSubBlocks, new() { Category = BlockCategory.SubBlock });
        config.BlockCounter.Increment(emptySubBlocks, new() { Category = BlockCategory.EmptySubBlock });

        if (emptySubBlocks == totalSubBlocks)
        {
            config.BlockCounter.Increment(1, new() { Category = BlockCategory.EmptyBlock });
        }
    }

    private void EncodeTuples(List<(int, int)> tuples, BitList output)
    {
        if (tuples.Count == 0)
        {
            Debug("All-zero mode");
            output.AddBit(0);
            return;
        }
        
        int K_RUN = (int)Math.Log2(GolombZeroRun);
        int K_VAL = (int)Math.Log2(GolombCoef);
        int K_COUNT = (int)Math.Log2(GolombCoefCount);
        
        Debug($"Normal mode ({tuples.Count})");
        output.AddBit(1);
        output.WriteUGR(tuples.Count - 1, K_COUNT);
        
        bool allOnes = true;
        foreach (var (_, coef) in tuples)
        {
            if (Math.Abs(coef) != 1) { allOnes = false; break; }
        }
        output.AddBit(allOnes ? 1 : 0);

        foreach (var (z, coef) in tuples)
        {
            output.WriteUGR(z, K_RUN);

            if (allOnes)
            {
                output.AddBit(coef == 1 ? 1 : 0);
            }
            else if (Math.Abs(coef) == 1)
            {
                output.AddBit(1); // signal 1-coef
                output.AddBit(coef == 1 ? 1 : 0); // signal sign
            }
            else
            {
                output.AddBit(0);
                output.AddBit(coef > 0 ? 1 : 0); // sign bit
                // |coef| is guaranteed >= 2, so shift down by 2
                output.WriteUGR(Math.Abs(coef) - 2, Math.Max(0, K_VAL - 1));
            }
        }
    }

    public void Decode(CodecConfig config, BitList bits, DataRegion<int> output)
    {
        using var _ = FlameRecorder.Scope();
        
        if (bits.ReadBit() == 0)
        {
            // all sub-blocks empty
            for (int y = 0; y < output.Height; y++)
            for (int x = 0; x < output.Width; x++)
            {
                output.Data[x, y] = 0;
            }
            
            return;
        }
        
        for (int yb = 0; yb < output.Height / 8; yb++)
        for (int xb = 0; xb < output.Width / 8; xb++)
        {
            var flat = new int[8*8];
            int decoded = 0;

            int K_RUN = (int)Math.Log2(GolombZeroRun);
            int K_VAL = (int)Math.Log2(GolombCoef);
            int K_COUNT = (int)Math.Log2(GolombCoefCount);

            if (bits.ReadBit() == 0)
            {
                // case CodingMode.AllZero
            }
            else
            {
                // case CodingMode.Normal
                int count = bits.ReadUGR(K_COUNT) + 1;
                bool allOnes = bits.ReadBit() == 1;
    
                for (int i = 0; i < count; i++)
                {
                    int run = bits.ReadUGR(K_RUN);
                    for (int j = 0; j < run; j++)
                        flat[decoded++] = 0;
        
                    if (allOnes || bits.ReadBit() == 1)
                    {
                        flat[decoded++] = bits.ReadBit() == 1 ? 1 : -1;
                    }
                    else
                    {
                        int sign = bits.ReadBit() == 1 ? 1 : -1;
                        int abs = bits.ReadUGR(Math.Max(0, K_VAL - 1)) + 2;
                        flat[decoded++] = sign * abs;
                    }
                }
            }
            
            int ix = 0;
            foreach (var (x, y) in ZigZag8x8)
            {
                output.Data[xb * 8 + x, yb * 8 + y] = flat[ix++];
            }
        }
    }
}