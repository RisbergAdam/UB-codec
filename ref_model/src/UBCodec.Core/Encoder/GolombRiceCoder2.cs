namespace UBCodec.Core.Encoder;

using UBCodec.Core.Utils;
using static UBCodec.Core.Utils.EncoderLog;

public class GolombRiceCoder2 : ICoder
{
    public int GolombM { get; set; } = 16; // GR parameter for coefficient values
    public int GolombZM { get; set; } = 8; // GR parameter for zero-run lengths

    // Fixed GR parameter (used as the shift K) for median-mode fields.
    // Both Encode and Decode must use this same value for a valid round-trip.
    private const int MedianK = 4;

    // ── coding modes (2-bit header) ───────────────────────────────────
    // 00 = all-zero, 01 = normal, 10 = median
    private enum CodingMode { AllZero = 0, Normal = 1, Median = 2 }

    public void Encode(CodecConfig config, DataRegion<int> input, BitList output)
    {
        using var _ = FlameRecorder.Scope();
        
        int total = input.Width * input.Height;
        var flat = new int[total];
        int ix = 0;

        // Block-interleaved scan: for each (x,y) within an 8x8 tile,
        // visit all sub-blocks before moving to the next (x,y)
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            for (int yb = 0; yb < input.Height / 8; yb++)
            for (int xb = 0; xb < input.Width / 8; xb++)
            {
                flat[ix++] = input.Data[xb * 8 + x, yb * 8 + y];
            }
        }
        
        int zeroes = 0;
        var tuples = new List<(int, int)>();
        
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
        int K_RUN = (int)Math.Log2(GolombZM);
        int K_VAL = (int)Math.Log2(GolombM);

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
                
                output.WriteUGR(tuples.Count, K_RUN);
                foreach (var (z, coef) in tuples)
                {
                    output.WriteUGR(z, K_RUN);
                    output.WriteGR(coef, K_VAL);
                }
                break;
        }
    }

    // ── mode detection ─────────────────────────────────────────────────

    /// <summary>
    /// Detect whether to use median-mode. Mode = most frequent non-zero coefficient.
    /// Returns true if sum of absolute deltas ≤ 10 AND all zero-runs are 0
    /// (coefficients are contiguous with no zeros between them).
    /// </summary>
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

    public void Decode(CodecConfig config, BitList bits, DataRegion<int> output)
    {
        using var _ = FlameRecorder.Scope();
        
        int total = output.Width * output.Height;
        var flat = new int[total];
        int decoded = 0;

        int K_RUN = (int)Math.Log2(GolombZM);
        int K_VAL = (int)Math.Log2(GolombM);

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
            int count = bits.ReadUGR(K_RUN);
            for (int i = 0; i < count; i++)
            {
                int run = bits.ReadUGR(K_RUN);
                for (int j = 0; j < run; j++)
                    flat[decoded++] = 0;

                flat[decoded++] = bits.ReadGR(K_VAL);
            }
        }


        // ── inverse block-interleaved scan ─────────────────────────────────
        int ix = 0;
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            for (int yb = 0; yb < output.Height / 8; yb++)
            for (int xb = 0; xb < output.Width / 8; xb++)
            {
                output.Data[xb * 8 + x, yb * 8 + y] = flat[ix++];
            }
        }
    }
}