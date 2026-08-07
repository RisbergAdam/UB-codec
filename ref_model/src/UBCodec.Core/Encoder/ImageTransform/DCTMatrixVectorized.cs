using System.Numerics;
using CommunityToolkit.HighPerformance;

namespace UBCodec.Core.Encoder.ImageTransform;

/// <summary>
/// Vectorized 8x8 integer DCT, bit-identical to <see cref="DCTMatrix"/>.
///
/// The transform is two 8x8 matrix products:
///   stage 1:  tmp[x, y] = sum_i M[i, y] * (input[x, i] - 127)
///   stage 2:  output[x, y] = (sum_i M[i, x] * tmp[i, y]) / (Q * Q)
///
/// The only dependency between the M-multiplication is along the column (y) index, so
/// the 8-wide rows can be processed in <see cref="Vector{T}"/> lanes at a time, which is
/// 8 lanes on x64 (AVX2) and 4 on ARM64 (NEON). Follows the same SIMD idiom used in
/// IntegerMotionVec / Distortion (System.Numerics, hardware-accel guard, scalar tail).
/// </summary>
public class DCTMatrixVectorized : ITransform8X8
{
    private static readonly int[,] M =
    {
        { 292, 405, 382, 343, 292, 229, 158, 81 },
        { 292, 343, 158, -81, -292, -405, -382, -229 },
        { 292, 229, -158, -405, -292, 81, 382, 343 },
        { 292, 81, -382, -229, 292, 343, -158, -405 },
        { 292, -81, -382, 229, 292, -343, -158, 405 },
        { 292, -229, -158, 405, -292, -81, 382, -343 },
        { 292, -343, 158, 81, -292, 405, -382, 229 },
        { 292, -405, 382, -343, 292, -229, 158, -81 },
    };

    private const int Q = 826;
    private static readonly int Qq = Q * Q;

    private readonly int _vecSize = Vector<int>.Count;
    private readonly int[,] _tmp = new int[8, 8];

    public void Forward(Span2D<byte> input, Span2D<int> output)
    {
        // Center the block: tmp[x, i] = input[x, i] - 127
        for (int x = 0; x < 8; x++)
        for (int i = 0; i < 8; i++)
            _tmp[x, i] = input[x, i] - 127;

        if (Vector.IsHardwareAccelerated && _vecSize <= 8 && 8 % _vecSize == 0)
        {
            ForwardVectorCore(output);
        }
        else
        {
            ForwardScalarCore(output);
        }
    }

    private void ForwardVectorCore(Span2D<int> output)
    {
        Span2D<int> tmp = _tmp.AsSpan2D();
        Span2D<int> m = M;

        // Stage 1: tmp[x, :] = sum_i M[i, :] * tmp[x, i]
        for (int x = 0; x < 8; x++)
        for (int y0 = 0; y0 < 8; y0 += _vecSize)
        {
            var acc = Vector<int>.Zero;
            for (int i = 0; i < 8; i++)
            {
                var mRow = new Vector<int>(m.GetRowSpan(i).Slice(y0, _vecSize));
                acc += new Vector<int>(_tmp[x, i]) * mRow;
            }
            acc.CopyTo(tmp.GetRowSpan(x).Slice(y0));
        }

        // Stage 2: output[x, :] = (sum_i M[i, x] * tmp[i, :]) / Qq
        for (int x = 0; x < 8; x++)
        for (int y0 = 0; y0 < 8; y0 += _vecSize)
        {
            var acc = Vector<int>.Zero;
            for (int i = 0; i < 8; i++)
            {
                var tRow = new Vector<int>(tmp.GetRowSpan(i).Slice(y0, _vecSize));
                acc += new Vector<int>(M[i, x]) * tRow;
            }
            StoreScaled(output, x, y0, acc);
        }
    }

    private void StoreScaled(Span2D<int> output, int x, int y0, Vector<int> acc)
    {
        // Integer division per element (truncated), matching DCTMatrix's s / (Q*Q)
        // for negative values, rather than relying on Vector<T> division semantics.
        for (int lane = 0; lane < _vecSize; lane++)
        {
            output[x, y0 + lane] = acc[lane] / Qq;
        }
    }

    private void ForwardScalarCore(Span2D<int> output)
    {
        // Stage 1: tmp[x, y] = sum_i M[i, y] * tmp[x, i]
        for (int x = 0; x < 8; x++)
        for (int y = 0; y < 8; y++)
        {
            int s = 0;
            for (int i = 0; i < 8; i++)
                s += _tmp[x, i] * M[i, y];
            _tmp[x, y] = s;
        }

        // Stage 2: output[x, y] = (sum_i M[i, x] * tmp[i, y]) / Qq
        for (int x = 0; x < 8; x++)
        for (int y = 0; y < 8; y++)
        {
            int s = 0;
            for (int i = 0; i < 8; i++)
                s += M[i, x] * _tmp[i, y];
            output[x, y] = s / Qq;
        }
    }

    public void Inverse(Span2D<int> input, Span2D<byte> output)
    {
        long norm = Qq;
        long round = norm / 2;

        // Stage 1: tmp[x, y] = sum_i M[y, i] * input[x, i]
        for (int x = 0; x < 8; x++)
        for (int y = 0; y < 8; y++)
        {
            int s = 0;
            for (int i = 0; i < 8; i++)
                s += M[y, i] * input[x, i];
            _tmp[x, y] = s;
        }

        // Stage 2: output[x, y] = clamp(round((sum_i M[x, i] * tmp[i, y]) / norm) + 127)
        for (int x = 0; x < 8; x++)
        for (int y = 0; y < 8; y++)
        {
            long s = 0;
            for (int i = 0; i < 8; i++)
                s += (long)M[x, i] * _tmp[i, y];
            var v = (int)(s >= 0 ? (s + round) / norm : -((-s + round) / norm));
            output[x, y] = (byte)Math.Clamp(v + 127, 0, 255);
        }
    }
}
