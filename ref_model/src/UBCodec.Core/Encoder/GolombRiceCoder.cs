namespace UBCodec.Core.Encoder;

using UBCodec.Core.Utils;
using static UBCodec.Core.Utils.EncoderLog;

public class GolombRiceCoder : ICoder
{
    public int GolombCoefCount { get; set; } = 2; // GR parameter for coefficient values
    public int GolombCoef { get; set; } = 8; // GR parameter for coefficient values
    public int GolombZeroRun { get; set; } = 2; // GR parameter for zero-run lengths
    
    private const int MedianK = 4;

    // ── coding modes (2-bit header) ───────────────────────────────────
    // 00 = all-zero, 01 = normal, 10 = median
    private enum CodingMode { AllZero = 0, Normal = 1, Median = 2 }
    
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

    public void Encode(int blockSize, int[,] input, BitList output)
    {
        using var _ = FlameRecorder.Scope();
        
        for (int yb = 0; yb < blockSize / 8; yb++)
        for (int xb = 0; xb < blockSize / 8; xb++)
        {
            Trace($"Encode block {xb}, {yb}");
            
            int ix = 0;
            var flat = new int[8*8];
            var tuples = new List<(int, int)>();
            int zeroes = 0;
            
            foreach (var (x, y) in ZigZag8x8)
            {
                flat[ix++] = input[xb * 8 + x, yb * 8 + y];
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

            EncodeTuples(tuples, output);
        }
    }

    private void EncodeTuples(List<(int, int)> tuples, BitList output)
    {
        // ── mode detection ────────────────────────────────────────────
        CodingMode mode;
        int modeValue = 0;

        if (tuples.Count == 0)
        {
            mode = CodingMode.AllZero;
        }
        else if (TryDetectMode(tuples, out modeValue))
        {
            mode = CodingMode.Median;
        }
        else
        {
            mode = CodingMode.Normal;
        }
        
        // Precompute log2 parameters once
        int K_RUN = (int)Math.Log2(GolombZeroRun);
        int K_VAL = (int)Math.Log2(GolombCoef);
        int K_COUNT = (int)Math.Log2(GolombCoefCount);

        switch (mode)
        {
            case CodingMode.AllZero:
                Debug("All-zero mode");
                output.AddBit(0);
                break;

            case CodingMode.Median:
                Debug($"Median mode ({modeValue}, {tuples.Count})");
                
                output.AddBit(1);
                output.AddBit(0);
                
                output.WriteGR(modeValue, MedianK);
                output.WriteUGR(tuples.Count, MedianK);
                break;

            case CodingMode.Normal:
                Debug($"Normal mode ({tuples.Count})");
                
                output.AddBit(1);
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
                break;
        }
    }
    
    private static bool TryDetectMode(List<(int z, int coeff)> tuples, out int modeValue)
    {
        modeValue = 0;

        if (tuples.Count == 0)
            return false;

        // median-mode only valid when no zeros between non-zero coeffs
        foreach (var (z, _) in tuples)
        {
            if (z != 0)
                return false;
        }

        var histogram = new Dictionary<int, int>();
        foreach (var (_, coeff) in tuples)
        {
            histogram.TryGetValue(coeff, out int c);
            histogram[coeff] = c + 1;
        }

        // most frequent non-zero coefficient
        int bestCount = 0;
        foreach (var kv in histogram)
        {
            if (kv.Value > bestCount)
            {
                bestCount = kv.Value;
                modeValue = kv.Key;
            }
        }

        // sum of absolute deltas from mode
        int error = 0;
        foreach (var (_, coeff) in tuples)
            error += Math.Abs(coeff - modeValue);

        return error <= 10;
    }

    public void Decode(int blockSize, BitList bits, int[,] output)
    {
        using var _ = FlameRecorder.Scope();
        
        for (int yb = 0; yb < blockSize / 8; yb++)
        for (int xb = 0; xb < blockSize / 8; xb++)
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
            else if (bits.ReadBit() == 0)
            {
                // case CodingMode.Median
                // These three fields are encoded with the fixed MedianK parameter (see Encode).
                int modeValue = bits.ReadGR(MedianK);
                int count = bits.ReadUGR(MedianK);

                for (int i = 0; i < count; i++)
                    flat[decoded++] = modeValue;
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
                output[xb * 8 + x, yb * 8 + y] = flat[ix++];
            }
        }
    }
}