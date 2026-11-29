using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using CommunityToolkit.HighPerformance;

namespace UBCodec.Core.Encoder.ImageTransform;

public class ButterflyTransform : ITransform8X8
{
    public void ForwardRef(Span2D<byte> input, Span2D<int> output)
    {
        var temp = new int[8, 8];
        
        for (var i = 0; i < 8; i++)
        {
            var row1 = input.GetRow(i).ToArray().Select(b => (int)b).ToArray();
            var row2 = D1ForwardBut(row1);
            for (var j = 0; j < 8; j++)
                temp[i, j] = row2[j];
        }

        for (var i = 0; i < 8; i++)
        {
            var col1 = temp.GetColumn(i).ToArray();
            var col2 = D1ForwardBut(col1);
            for (var j = 0; j < 8; j++)
                output[j, i] = col2[j] / 1024 / 1024;
        }
    }
    
    private const int ConstBits = 10;
    private const int IntermediateBits = 2;
    private const double Scale = 1 << ConstBits;
    
    private static int c0 = (int) Math.Round(Scale * Math.Sqrt(1.0/4.0) * (1.0 / Math.Sqrt(2.0)) * Math.Cos(Math.PI*0.0 * 1.0 / 16.0));
    private static int c1 = (int) Math.Round(Scale * Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*1.0 * 1.0 / 16.0));
    private static int c2 = (int) Math.Round(Scale * Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*2.0 * 1.0 / 16.0));
    private static int c3 = (int) Math.Round(Scale * Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*3.0 * 1.0 / 16.0));
    private static int c4 = (int) Math.Round(Scale * Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*5.0 * 1.0 / 16.0));
    private static int c5 = (int) Math.Round(Scale * Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*6.0 * 1.0 / 16.0));
    private static int c6 = (int) Math.Round(Scale * Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*7.0 * 1.0 / 16.0));
    
    public void Forward(Span2D<byte> input, Span2D<int> output)
    {
        var v0 = LoadByteToInt(input.GetRowSpan(0));
        var v1 = LoadByteToInt(input.GetRowSpan(1));
        var v2 = LoadByteToInt(input.GetRowSpan(2));
        var v3 = LoadByteToInt(input.GetRowSpan(3));
        var v4 = LoadByteToInt(input.GetRowSpan(4));
        var v5 = LoadByteToInt(input.GetRowSpan(5));
        var v6 = LoadByteToInt(input.GetRowSpan(6));
        var v7 = LoadByteToInt(input.GetRowSpan(7));

        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5,  ref v6, ref v7);
        D1ForwardVec(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, shift: ConstBits - IntermediateBits);
        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5,  ref v6, ref v7);
        D1ForwardVec(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, shift: ConstBits + IntermediateBits);

        v0.CopyTo(output.GetRowSpan(0));
        v1.CopyTo(output.GetRowSpan(1));
        v2.CopyTo(output.GetRowSpan(2));
        v3.CopyTo(output.GetRowSpan(3));
        v4.CopyTo(output.GetRowSpan(4));
        v5.CopyTo(output.GetRowSpan(5));
        v6.CopyTo(output.GetRowSpan(6));
        v7.CopyTo(output.GetRowSpan(7));
    }

    private void D1ForwardVec(ref Vector256<int> v0, ref Vector256<int> v1,
        ref Vector256<int> v2, ref Vector256<int> v3,
        ref Vector256<int> v4, ref Vector256<int> v5,
        ref Vector256<int> v6, ref Vector256<int> v7, int shift)
    {
        var s0 = v0 + v7;
        var s1 = v1 + v6;
        var s2 = v2 + v5;
        var s3 = v3 + v4;

        var d0 = v0 - v7;
        var d1 = v1 - v6;
        var d2 = v2 - v5;
        var d3 = v3 - v4;
        
        var ss0 = s0 + s3;
        var ss1 = s1 + s2;
        var ss2 = s0 - s3;
        var ss3 = s1 - s2;

        // const int shift = ConstBits - IntermediateBits;
        var half = Vector256.Create(1 << (shift - 1));

        v0 = ((ss0 + ss1) * c0 + half) >> shift;
        v1 = ((d0 * c1 + d3 * c6) + (d1 * c3 + d2 * c4) + half) >> shift;
        v2 = (ss2 * c2 + ss3 * c5 + half) >> shift;
        v3 = ((d0 * c3 - d3 * c4) - (d2 * c1 + d1 * c6) + half) >> shift;
        v4 = ((ss0 - ss1) * c0 + half) >> shift;
        v5 = ((d0 * c4 + d3 * c3) - (d1 * c1 - d2 * c6) + half) >> shift;
        v6 = (ss2 * c5 - ss3 * c2 + half) >> shift;
        v7 = ((d0 * c6 - d3 * c1) + (d2 * c3 - d1 * c4) + half) >> shift;
    }
    
    private void D1InverseVec(ref Vector256<int> v0, ref Vector256<int> v1,
        ref Vector256<int> v2, ref Vector256<int> v3,
        ref Vector256<int> v4, ref Vector256<int> v5,
        ref Vector256<int> v6, ref Vector256<int> v7, int shift)
    {
        // const int shift = ConstBits + IntermediateBits;
        var half = Vector256.Create(1 << (shift - 1));
        
        var ss0 = (v0 + v4) * c0;
        var ss1 = (v0 - v4) * c0;
        var ss2 = v2 * c2 + v6 * c5;
        var ss3 = v2 * c5 - v6 * c2;

        var s0 = ss0 + ss2;
        var s3 = ss0 - ss2;
        var s1 = ss1 + ss3;
        var s2 = ss1 - ss3;
        
        var d0 = v1 * c1 + v3 * c3 + v5 * c4 + v7 * c6;
        var d1 = v1 * c3 - v3 * c6 - v5 * c1 - v7 * c4;
        var d2 = v1 * c4 - v3 * c1 + v5 * c6 + v7 * c3;
        var d3 = v1 * c6 - v3 * c4 + v5 * c3 - v7 * c1;
        
        v0 = (s0 + d0 + half) >> shift;
        v7 = (s0 - d0 + half) >> shift;
        v1 = (s1 + d1 + half) >> shift;
        v6 = (s1 - d1 + half) >> shift;
        v2 = (s2 + d2 + half) >> shift;
        v5 = (s2 - d2 + half) >> shift;
        v3 = (s3 + d3 + half) >> shift;
        v4 = (s3 - d3 + half) >> shift;
    }

    private int[] D1ForwardRef(int[] input)
    {
        var result = new int[8];

        for (var k = 0; k < 8; k++)
        {
            var sum = 0.0;
            for (var n = 0; n < 8; n++)
                sum += input[n] * Math.Cos(Math.PI / 8.0 * k * (n + 0.5));

            var s = k == 0 ? Math.Sqrt(0.5) : 1.0;
            
            result[k] = (int) Math.Round(Math.Sqrt(2.0 / 8.0) * s * sum * 64.0);
        }

        return result;
    }
    
    private int[] D1ForwardBut(int[] i)
    {
        var r = new int[8];

        var s0 = i[0] + i[7];
        var s1 = i[1] + i[6];
        var s2 = i[2] + i[5];
        var s3 = i[3] + i[4];
        
        var d0 = i[0] - i[7];
        var d1 = i[1] - i[6];
        var d2 = i[2] - i[5];
        var d3 = i[3] - i[4];

        var ss0 = s0 + s3;
        var ss1 = s1 + s2;
        var ss2 = s0 - s3;
        var ss3 = s1 - s2;
        
        r[0] = (ss0 + ss1) * c0;
        r[1] = (d0 * c1 + d3 * c6) + (d1 * c3 + d2 * c4);
        r[2] = ss2 * c2 + ss3 * c5;
        r[3] = (d0 * c3 - d3 * c4) - (d2 * c1 + d1 * c6);
        r[4] = (ss0 - ss1) * c0;
        r[5] = (d0 * c4 + d3 * c3) - (d1 * c1 - d2 * c6);
        r[6] = ss2 * c5 - ss3 * c2;
        r[7] = (d0 * c6 - d3 * c1) + (d2 * c3 - d1 * c4);

        return r;
    }

    public void Inverse(Span2D<int> input, Span2D<byte> output)
    {
        var v0 = Vector256.Create<int>(input.GetRowSpan(0));
        var v1 = Vector256.Create<int>(input.GetRowSpan(1));
        var v2 = Vector256.Create<int>(input.GetRowSpan(2));
        var v3 = Vector256.Create<int>(input.GetRowSpan(3));
        var v4 = Vector256.Create<int>(input.GetRowSpan(4));
        var v5 = Vector256.Create<int>(input.GetRowSpan(5));
        var v6 = Vector256.Create<int>(input.GetRowSpan(6));
        var v7 = Vector256.Create<int>(input.GetRowSpan(7));

        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5,  ref v6, ref v7);
        D1InverseVec(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, shift: ConstBits - IntermediateBits);
        Transpose8x8(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5,  ref v6, ref v7);
        D1InverseVec(ref v0, ref v1, ref v2, ref v3, ref v4, ref v5, ref v6, ref v7, shift: ConstBits + IntermediateBits);

        StoreIntToByte(v0, output.GetRowSpan(0));
        StoreIntToByte(v1, output.GetRowSpan(1));
        StoreIntToByte(v2, output.GetRowSpan(2));
        StoreIntToByte(v3, output.GetRowSpan(3));
        StoreIntToByte(v4, output.GetRowSpan(4));
        StoreIntToByte(v5, output.GetRowSpan(5));
        StoreIntToByte(v6, output.GetRowSpan(6));
        StoreIntToByte(v7, output.GetRowSpan(7));
    }
    
    private Vector256<int> LoadByteToInt(Span<byte> input)
    {
        ulong raw8Bytes = Unsafe.ReadUnaligned<ulong>(in input[0]);
        var bytes = Vector128.CreateScalar(raw8Bytes).AsByte();
        var (lo, hi) = Vector128.Widen(Vector128.WidenLower(bytes));
        return Vector256.Create(lo, hi).AsInt32();
    }

    private void StoreIntToByte(Vector256<int> input, Span<byte> output)
    {
        for (var i = 0; i < 8; i++)
            output[i] = (byte) Math.Clamp(input[i], 0, 255);
    }
    
    private static void Transpose8x8(
        ref Vector256<int> v0, ref Vector256<int> v1,
        ref Vector256<int> v2, ref Vector256<int> v3,
        ref Vector256<int> v4, ref Vector256<int> v5,
        ref Vector256<int> v6, ref Vector256<int> v7)
    {
        static void Transpose4x4(
            Vector128<int> a0, Vector128<int> a1, Vector128<int> a2, Vector128<int> a3,
            out Vector128<int> r0, out Vector128<int> r1, out Vector128<int> r2, out Vector128<int> r3)
        {
            r0 = Vector128.Create(a0[0], a1[0], a2[0], a3[0]);
            r1 = Vector128.Create(a0[1], a1[1], a2[1], a3[1]);
            r2 = Vector128.Create(a0[2], a1[2], a2[2], a3[2]);
            r3 = Vector128.Create(a0[3], a1[3], a2[3], a3[3]);
        }

        Transpose4x4(v0.GetLower(), v1.GetLower(), v2.GetLower(), v3.GetLower(), out var tl0, out var tl1, out var tl2, out var tl3);
        Transpose4x4(v4.GetLower(), v5.GetLower(), v6.GetLower(), v7.GetLower(), out var bl0, out var bl1, out var bl2, out var bl3);
        Transpose4x4(v0.GetUpper(), v1.GetUpper(), v2.GetUpper(), v3.GetUpper(), out var tr0, out var tr1, out var tr2, out var tr3);
        Transpose4x4(v4.GetUpper(), v5.GetUpper(), v6.GetUpper(), v7.GetUpper(), out var br0, out var br1, out var br2, out var br3);

        v0 = Vector256.Create(tl0, bl0);
        v1 = Vector256.Create(tl1, bl1);
        v2 = Vector256.Create(tl2, bl2);
        v3 = Vector256.Create(tl3, bl3);
        v4 = Vector256.Create(tr0, br0);
        v5 = Vector256.Create(tr1, br1);
        v6 = Vector256.Create(tr2, br2);
        v7 = Vector256.Create(tr3, br3);
    }
}