using System;
using System.Collections.Generic;
using UBCodec.Core.Utils;
using static UBCodec.Core.Utils.EncoderLog;

namespace UBCodec.Core.Encoder;

public class GeminiRiceCoder : ICoder
{
    public int GolombM { get; set; } = 16;
    public int GolombZM { get; set; } = 4;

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

        int subBlocksX = input.Width / 8;
        int subBlocksY = input.Height / 8;
        int totalSubBlocks = subBlocksX * subBlocksY;

        // 1. Find minimum non-zero magnitude across the macroblock
        int minAbs = int.MaxValue;
        for (int y = 0; y < input.Height; y++)
        for (int x = 0; x < input.Width; x++)
        {
            int v = Math.Abs(input.Data[x, y]);
            if (v > 0 && v < minAbs)
                minAbs = v;
        }

        if (minAbs == int.MaxValue)
        {
            Debug("All-zero mode");
            output.AddBit(0);
            return;
        }

        // Macroblock has non-zero data
        output.AddBit(1);

        // Encode whether minAbs == 5 (1 bit) or different
        if (minAbs == 5)
        {
            output.AddBit(1);
        }
        else
        {
            output.AddBit(0);
            WriteCappedGR(output, minAbs - 1, 2);
        }

        // Extract tuples for all sub-blocks
        var subBlockTuples = new List<(int z, int coef)>[totalSubBlocks];
        int activeCount = 0;
        int idx = 0;

        for (int yb = 0; yb < subBlocksY; yb++)
        for (int xb = 0; xb < subBlocksX; xb++)
        {
            var tuples = new List<(int z, int coef)>(16);
            int zeroes = 0;

            foreach (var (x, y) in ZigZag8x8)
            {
                int coef = input.Data[xb * 8 + x, yb * 8 + y];
                if (coef == 0)
                {
                    zeroes++;
                }
                else
                {
                    tuples.Add((zeroes, coef));
                    zeroes = 0;
                }
            }

            if (tuples.Count > 0)
                activeCount++;

            subBlockTuples[idx++] = tuples;
        }

        // Compact active sub-block mask
        if (totalSubBlocks > 1)
        {
            if (activeCount == totalSubBlocks)
            {
                output.AddBit(1); // All 4 quadrants active (1 bit)
            }
            else
            {
                output.AddBit(0);
                bool anyActiveSoFar = false;
                for (int s = 0; s < totalSubBlocks; s++)
                {
                    bool mustBeActive = (s == totalSubBlocks - 1 && !anyActiveSoFar);
                    if (!mustBeActive)
                    {
                        bool active = subBlockTuples[s].Count > 0;
                        output.AddBit(active ? 1 : 0);
                        if (active) anyActiveSoFar = true;
                    }
                }
            }
        }

        // Encode each active 8x8 sub-block
        for (int s = 0; s < totalSubBlocks; s++)
        {
            var tuples = subBlockTuples[s];
            int count = tuples.Count;
            if (count == 0) continue;

            WriteCappedGR(output, count - 1, 1);

            // 1. Encode levels in reverse order:
            // While in the high-freq tail (inTail == true), u==0 gets a 1-bit '0' prefix (2 bits total with sign!).
            // Once we hit a larger coefficient (u >= 2), we exit the tail and code u directly with K=2 (saving 1 bit per low-freq coeff!).
            bool inTail = true;
            int totalZeros = 0;

            for (int i = count - 1; i >= 0; i--)
            {
                var (z, coef) = tuples[i];
                totalZeros += z;

                int u = Math.Abs(coef) - minAbs;

                if (inTail)
                {
                    if (u == 0)
                    {
                        output.AddBit(0);
                    }
                    else
                    {
                        output.AddBit(1);
                        WriteCappedGR(output, u - 1, 1);
                    }

                    if (u >= 2)
                        inTail = false;
                }
                else
                {
                    WriteCappedGR(output, u, 2);
                }

                output.AddBit(coef < 0 ? 1 : 0);
            }

            // 2. CAVLC totalZeros + reverse bounded run_before coding
            if (count < 64)
            {
                int kTotal = count == 1 ? 1 : 2;
                WriteCappedGR(output, totalZeros, kTotal);

                int zerosLeft = totalZeros;
                for (int i = count - 1; i >= 1 && zerosLeft > 0; i--)
                {
                    int z = tuples[i].z;
                    WriteBoundedRun(output, z, zerosLeft);
                    zerosLeft -= z;
                }
            }
        }
    }

    public void Decode(CodecConfig config, BitList bits, DataRegion<int> output)
    {
        using var _ = FlameRecorder.Scope();

        Array.Clear(output.Data, 0, output.Data.Length);

        int subBlocksX = output.Width / 8;
        int subBlocksY = output.Height / 8;
        int totalSubBlocks = subBlocksX * subBlocksY;

        if (bits.ReadBit() == 0)
            return;

        int minAbs = (bits.ReadBit() == 1) ? 5 : (ReadCappedGR(bits, 2) + 1);

        Span<bool> activeMask = stackalloc bool[totalSubBlocks];
        if (totalSubBlocks == 1)
        {
            activeMask[0] = true;
        }
        else if (bits.ReadBit() == 1)
        {
            for (int s = 0; s < totalSubBlocks; s++)
                activeMask[s] = true;
        }
        else
        {
            bool anyActiveSoFar = false;
            for (int s = 0; s < totalSubBlocks; s++)
            {
                bool mustBeActive = (s == totalSubBlocks - 1 && !anyActiveSoFar);
                if (mustBeActive)
                {
                    activeMask[s] = true;
                }
                else
                {
                    bool active = bits.ReadBit() == 1;
                    activeMask[s] = active;
                    if (active) anyActiveSoFar = true;
                }
            }
        }

        Span<int> coefs = stackalloc int[64];
        Span<int> runs = stackalloc int[64];
        int sIdx = 0;

        for (int yb = 0; yb < subBlocksY; yb++)
        for (int xb = 0; xb < subBlocksX; xb++)
        {
            if (!activeMask[sIdx++])
                continue;

            int count = ReadCappedGR(bits, 1) + 1;
            bool inTail = true;

            for (int i = count - 1; i >= 0; i--)
            {
                int u;
                if (inTail)
                {
                    u = (bits.ReadBit() == 0) ? 0 : (ReadCappedGR(bits, 1) + 1);
                    if (u >= 2)
                        inTail = false;
                }
                else
                {
                    u = ReadCappedGR(bits, 2);
                }

                int sign = bits.ReadBit();
                int abs = u + minAbs;
                coefs[i] = sign == 1 ? -abs : abs;
            }

            runs.Slice(0, count).Clear();
            if (count < 64)
            {
                int kTotal = count == 1 ? 1 : 2;
                int zerosLeft = ReadCappedGR(bits, kTotal);

                for (int i = count - 1; i >= 1 && zerosLeft > 0; i--)
                {
                    int z = ReadBoundedRun(bits, zerosLeft);
                    runs[i] = z;
                    zerosLeft -= z;
                }
                runs[0] = zerosLeft;
            }

            int zzIndex = 0;
            for (int i = 0; i < count; i++)
            {
                zzIndex += runs[i];
                var (x, y) = ZigZag8x8[zzIndex++];
                output.Data[xb * 8 + x, yb * 8 + y] = coefs[i];
            }
        }
    }

    /// <summary>
    /// Truncated-unary bounded run encoder:
    /// Never writes a delimiter bit if z reaches zerosLeft (for zerosLeft <= 4).
    /// </summary>
    private static void WriteBoundedRun(BitList bits, int z, int zerosLeft)
    {
        if (zerosLeft <= 4)
        {
            // Pure truncated unary on [0 .. zerosLeft]:
            // e.g. for zerosLeft=2: 0->'0', 1->'10', 2->'11'
            for (int i = 0; i < z; i++)
                bits.AddBit(1);
            if (z < zerosLeft)
                bits.AddBit(0);
            return;
        }

        // For zerosLeft >= 5:
        if (z == 0)
        {
            bits.AddBit(0);
        }
        else if (z == 1)
        {
            bits.AddBit(1);
            bits.AddBit(0);
        }
        else if (z == 2)
        {
            bits.AddBit(1);
            bits.AddBit(1);
            bits.AddBit(0);
        }
        else
        {
            bits.AddBit(1);
            bits.AddBit(1);
            bits.AddBit(1);
            WriteCappedGR(bits, z - 3, 1);
        }
    }

    private static int ReadBoundedRun(BitList bits, int zerosLeft)
    {
        if (zerosLeft <= 4)
        {
            int z = 0;
            while (z < zerosLeft && bits.ReadBit() == 1)
                z++;
            return z;
        }

        if (bits.ReadBit() == 0) return 0;
        if (bits.ReadBit() == 0) return 1;
        if (bits.ReadBit() == 0) return 2;
        return ReadCappedGR(bits, 1) + 3;
    }

    private static void WriteCappedGR(BitList bits, int value, int K)
    {
        int Q = value >> K;
        int R = value & ((1 << K) - 1);

        if (Q < 3)
        {
            for (int i = 0; i < Q; i++)
                bits.AddBit(1);
            bits.AddBit(0);
        }
        else
        {
            bits.AddBit(1);
            bits.AddBit(1);
            bits.AddBit(1);
            WriteExpGolomb0(bits, Q - 3);
        }

        for (int i = K - 1; i >= 0; i--)
            bits.AddBit((R >> i) & 1);
    }

    private static int ReadCappedGR(BitList bits, int K)
    {
        int Q = 0;
        while (Q < 3 && bits.ReadBit() == 1)
            Q++;

        if (Q == 3)
            Q = 3 + ReadExpGolomb0(bits);

        int R = 0;
        for (int i = K - 1; i >= 0; i--)
        {
            if (bits.ReadBit() == 1)
                R |= (1 << i);
        }

        return (Q << K) | R;
    }

    private static void WriteExpGolomb0(BitList bits, int value)
    {
        int shifted = value + 1;
        int numBits = 31 - int.LeadingZeroCount(shifted);

        for (int i = 0; i < numBits; i++)
            bits.AddBit(1);
        bits.AddBit(0);

        for (int i = numBits - 1; i >= 0; i--)
            bits.AddBit((shifted >> i) & 1);
    }

    private static int ReadExpGolomb0(BitList bits)
    {
        int numBits = 0;
        while (bits.ReadBit() == 1)
            numBits++;

        int shifted = 1 << numBits;
        for (int i = numBits - 1; i >= 0; i--)
        {
            if (bits.ReadBit() == 1)
                shifted |= (1 << i);
        }

        return shifted - 1;
    }
}