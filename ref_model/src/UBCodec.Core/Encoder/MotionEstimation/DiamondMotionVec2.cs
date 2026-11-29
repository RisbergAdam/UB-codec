using System.Numerics;
using CommunityToolkit.HighPerformance;
using UBCodec.Core.Utils;

namespace UBCodec.Core.Encoder.MotionEstimation;

public class DiamondMotionVec2 : IMotionEstimator
{
    public FlameRecorder? Recorder { get; set; }
    
    // Downsample factor for the coarse pass of the hierarchical search.
    private const int DownsampleFactor = 8;

    // Diamond search patterns, expressed as (dx, dy) offsets applied to the
    // current search centre. LDSP (Large Diamond Search Pattern) uses a step of
    // 2; SDSP (Small Diamond Search Pattern) uses a step of 1 for the final
    // refinement. The centre (0, 0) is included so we can detect convergence.
    private static readonly (int Dx, int Dy)[] LargeDiamond =
    {
        ( 0,  0),
        (-4,  0), ( 4,  0), ( 0, -4), ( 0,  4),
        (-2, -2), (-2,  2), ( 2, -2), ( 2,  2),
    };

    private static readonly (int Dx, int Dy)[] SmallDiamond =
    {
        ( 0,  0),
        (-1,  0), ( 1,  0), ( 0, -1), ( 0,  1),
    };

    // Tunables for the fast path.
    private const int Lambda = 16;             // rate-distortion weight for MV bits
    private const double ZeroThreshold = 2.0;  // mean-abs-diff below which zero-MV is chosen
    private const double GoodThreshold = 4.0;  // mean-abs-diff below which the best predictor is accepted

    // Reused buffers for the coarse (downsampled) pass: sized once, then reused across
    // every block so the per-block path allocates nothing.
    private byte[,] _coarseSourceBuf = new byte[0, 0];
    private byte[,] _coarseTemplateBuf = new byte[0, 0];

    public EstimatedMotion Estimate(Span2D<byte> source, Span2D<byte> template)
    {
        using var _ = Recorder?.Scope("Estimate_Diamond");
        
        // The buffers are byte[width, height] indexed [x, y] with x = first index.
        // Span2D maps span[a, b] == array[a, b], so the FIRST span index is x.
        // Keep the same convention as IntegerMotionRef: template(x, y) vs source(x + dx, y + dy).
        int padX = source.Height - template.Height; // search range for the x (first) index
        int padY = source.Width - template.Width;   // search range for the y (second) index
        long n = (long)template.Width * template.Height;

        // Zero MV in window coordinates (the template centred in the search window).
        int zx = padX / 2;
        int zy = padY / 2;

        // --- Zero-MV early exit: on static content the block barely moves, so stop here.
        long zeroSad = Sad(source, template, zx, zy, long.MaxValue);
        if (zeroSad / (double)n <= ZeroThreshold)
            return new EstimatedMotion { X = zx, Y = zy, Error = (float)zeroSad / n };

        // --- Coarse pass: find the rough global-minimum basin on downsampled images.
        // Downsampling averages out the high-frequency "needles" that make the SAD
        // surface multi-modal, so the diamond lands in the correct basin instead of
        // a spurious local minimum of the full-resolution surface.
        int coarseX = 0;
        int coarseY = 0;

        var s = Recorder?.Scope("Downsample");
        var coarseSource = DownsampleInto(source, ref _coarseSourceBuf);
        var coarseTemplate = DownsampleInto(template, ref _coarseTemplateBuf);
        s?.Dispose();

        int coarsePadX = coarseSource.Height - coarseTemplate.Height;
        int coarsePadY = coarseSource.Width - coarseTemplate.Width;

        long coarseBest = long.MaxValue;

        RunDiamond(coarseSource, coarseTemplate, coarsePadX, coarsePadY,
                    coarsePadX / 2, coarsePadY / 2,
                    ref coarseBest, ref coarseX, ref coarseY);

        // --- Predictor-first flow: evaluate {zero, coarse} and seed a single descent from
        // the cheaper one. Costs include a lambda*bits term so a marginally-lower SAD that
        // needs a much larger MV is rejected.
        int f = DownsampleFactor;
        int coarseSeedX = Math.Clamp(coarseX * f, 0, padX);
        int coarseSeedY = Math.Clamp(coarseY * f, 0, padY);

        long bestSad = zeroSad;
        long bestCost = Cost(zeroSad, 0, 0);
        int bestX = zx;
        int bestY = zy;

        long coarseSad = Sad(source, template, coarseSeedX, coarseSeedY, long.MaxValue);
        long coarseCost = Cost(coarseSad, coarseSeedX - zx, coarseSeedY - zy);
        if (coarseCost < bestCost)
        {
            bestCost = coarseCost;
            bestSad = coarseSad;
            bestX = coarseSeedX;
            bestY = coarseSeedY;
        }

        // --- Best-predictor early exit: if the best predictor is already good, skip the
        // refinement diamond entirely.
        if (bestSad / (double)n <= GoodThreshold)
            return new EstimatedMotion { X = bestX, Y = bestY, Error = (float)bestSad / n };

        // --- Single 4-point diamond descent + SDSP refinement seeded at the best predictor.
        RunDiamond(source, template, padX, padY, bestX, bestY,
                   ref bestSad, ref bestX, ref bestY);

        return new EstimatedMotion {
            X = bestX,
            Y = bestY,
            Error = (float)bestSad / n
        };
    }

    /// <summary>
    /// Downsamples <paramref name="src"/> by <see cref="DownsampleFactor"/> using a
    /// box (averaging) filter, preserving the same (x first index, y second index)
    /// layout so the same motion-search convention applies. Output size is
    /// Height/factor x Width/factor (floor division).
    /// </summary>
    /// <summary>
    /// Downsamples <paramref name="src"/> by <see cref="DownsampleFactor"/> using a
    /// box (averaging) filter into the reused <paramref name="buffer"/>, returning a
    /// Span2D over it. The buffer is only (re)allocated when its size changes, so the
    /// per-block hot path allocates nothing.
    /// </summary>
    private static Span2D<byte> DownsampleInto(Span2D<byte> src, ref byte[,] buffer)
    {
        int f = DownsampleFactor;
        int h = src.Height / f;
        int w = src.Width / f;
        EnsureBuffer(ref buffer, h, w);

        for (int x = 0; x < h; x++)
        for (int y = 0; y < w; y++)
        {
            long sum = 0;
            for (int i = 0; i < f; i++)
            for (int j = 0; j < f; j++)
                sum += src[x * f + i, y * f + j];
            buffer[x, y] = (byte)(sum / (f * f));
        }

        return new Span2D<byte>(buffer);
    }

    private static void EnsureBuffer(ref byte[,] buffer, int h, int w)
    {
        if (buffer.GetLength(0) != h || buffer.GetLength(1) != w)
            buffer = new byte[h, w];
    }

    /// <summary>
    /// Estimated number of bits to code a motion-vector component of magnitude
    /// <paramref name="d"/> (an order-0 exp-Golomb-style estimate).
    /// </summary>
    private static int MvBits(int d)
    {
        if (d == 0) return 1;
        return (int)Math.Ceiling(Math.Log2((uint)Math.Abs(d) + 1)) + 1;
    }

    /// <summary>
    /// Rate-distortion cost of a candidate: SAD plus lambda times the MV bit count.
    /// </summary>
    private static long Cost(long sad, int mvx, int mvy) =>
        sad + (long)Lambda * (MvBits(mvx) + MvBits(mvy));

    /// <summary>
    /// Performs an LDSP+SDSP diamond search seeded at (seedX, seedY), updating the
    /// global best (via <paramref name="bestSad"/>/<paramref name="bestX"/>/<paramref name="bestY"/>)
    /// as cheaper candidates are found. Candidates are selected by the rate-distortion
    /// cost (SAD + lambda*bits); the SAD value alone drives the early-abort threshold.
    /// </summary>
    private void RunDiamond(
        Span2D<byte> source, Span2D<byte> template,
        int padX, int padY, int seedX, int seedY,
        ref long bestSad, ref int bestX, ref int bestY)
    {
        using var _ = Recorder?.Scope("RunDiamond");

        int zx = padX / 2;
        int zy = padY / 2;
        long bestCost = Cost(bestSad, bestX - zx, bestY - zy);

        int cx = seedX;
        int cy = seedY;

        // --- Large Diamond Search Pattern (step 2) ---
        // Iterate the 9-point diamond, tracking the best point via LOCAL bests
        // (the current seed's basin) so the diamond descends within its own basin.
        while (true)
        {
            bool centerIsBest = true;
            long centerCost = long.MaxValue;
            int localX = cx;
            int localY = cy;

            foreach (var (dx, dy) in LargeDiamond)
            {
                int px = cx + dx;
                int py = cy + dy;
                long sad = Evaluate(source, template, padX, padY, px, py, bestSad);
                if (sad == long.MaxValue)
                    continue;

                long cost = Cost(sad, px - zx, py - zy);
                if (cost < centerCost)
                {
                    centerCost = cost;
                    localX = px;
                    localY = py;
                    centerIsBest = dx == 0 && dy == 0;
                }
            }

            cx = localX;
            cy = localY;

            if (centerIsBest)
                break;
        }

        // --- Small Diamond Search Pattern (step 1) ---
        // Final single-step refinement around the converged centre, updating the caller's
        // global (bestSad, bestX, bestY) when a cheaper point is found.
        foreach (var (dx, dy) in SmallDiamond)
        {
            int px = cx + dx;
            int py = cy + dy;
            long sad = Evaluate(source, template, padX, padY, px, py, bestSad);
            if (sad == long.MaxValue)
                continue;

            long cost = Cost(sad, px - zx, py - zy);
            if (cost < bestCost)
            {
                bestCost = cost;
                bestSad = sad;
                bestX = px;
                bestY = py;
            }
        }
    }

    /// <summary>
    /// Evaluates the SAD of a candidate offset (px, py), clamped to the valid
    /// window. Out-of-bounds candidates return without doing any pixel work. When
    /// the partial SAD already meets <paramref name="abortThreshold"/>, the SAD
    /// routine returns <see cref="long.MaxValue"/> to signal "not better than the
    /// current best".
    /// </summary>
    private static long Evaluate(
        Span2D<byte> source, Span2D<byte> template,
        int padX, int padY, int px, int py, long abortThreshold)
    {
        if (px < 0 || px > padX || py < 0 || py > padY)
            return long.MaxValue;

        return Sad(source, template, px, py, abortThreshold);
    }

    /// <summary>
    /// Sum of absolute differences between the template and the source at offset
    /// (dx, dy). The inner loop is vectorized with System.Numerics.Vector when the
    /// hardware supports it, with a scalar tail for the remaining pixels.
    ///
    /// Vector&lt;byte&gt;.Count is 16 on ARM64 (NEON) and 32 on x64 (AVX2).
    /// The first array index is x; the second index (y) is contiguous in memory,
    /// so GetRowSpan(x + dx) is the vertical line at x + dx and we slide along y.
    /// </summary>
    private static long Sad(Span2D<byte> source, Span2D<byte> template, int dx, int dy, long abortThreshold)
    {
        long sad = 0;
        int vecSize = Vector<byte>.Count;

        for (int x = 0; x < template.Height; x++)
        {
            ReadOnlySpan<byte> srcCol = source.GetRowSpan(x + dx);
            ReadOnlySpan<byte> tmpCol = template.GetRowSpan(x);

            int y = 0;
            int height = template.Width;

            // Unified Hardware-Accelerated SIMD loop
            if (Vector.IsHardwareAccelerated && height >= vecSize)
            {
                // Accumulate into ushorts to prevent byte overflow (max 255)
                Vector<ushort> acc = Vector<ushort>.Zero;

                for (; y <= height - vecSize; y += vecSize)
                {
                    // Slice to the current offset, the JIT converts this directly into unaligned vector loads (vld1q_u8 / vmovdqu)
                    var vSrc = new Vector<byte>(srcCol.Slice(y + dy));
                    var vTmp = new Vector<byte>(tmpCol.Slice(y));

                    // Cross-platform Absolute Difference trick for unsigned bytes: Max(a, b) - Min(a, b)
                    var max = Vector.Max(vSrc, vTmp);
                    var min = Vector.Min(vSrc, vTmp);
                    var diff = Vector.Subtract(max, min);

                    // Widen the 8-bit differences into 16-bit to safely add them up
                    Vector.Widen(diff, out Vector<ushort> diffLow, out Vector<ushort> diffHigh);

                    acc = Vector.Add(acc, diffLow);
                    acc = Vector.Add(acc, diffHigh);
                }

                sad += Vector.Sum(acc);
            }

            // Scalar fallback handles remaining pixels (e.g., if height is not a multiple of the vector size)
            for (; y < height; y++)
            {
                sad += Math.Abs(tmpCol[y] - srcCol[y + dy]);
            }

            // Early abort: once the partial SAD is no better than the current best,
            // there is no point computing the remaining rows.
            if (sad >= abortThreshold)
                return long.MaxValue;
        }

        return sad;
    }
}