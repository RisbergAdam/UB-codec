using CommunityToolkit.HighPerformance;

namespace UBCodec.Core.Encoder.ImageTransform;

public class ButterflyTransform : ITransform8X8
{
    public void Forward(Span2D<byte> input, Span2D<int> output)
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
            var col1 = temp.GetColumn(i).ToArray().Select(b => (int)b).ToArray();
            var col2 = D1ForwardBut(col1);
            for (var j = 0; j < 8; j++)
                output[j, i] = col2[j] / 64 / 64;
        }
    }

    public int[] D1ForwardRef(int[] input)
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

    private double c0 = Math.Sqrt(1.0/4.0) * (1.0 / Math.Sqrt(2.0)) * Math.Cos(Math.PI*0.0 * 1.0 / 16.0);
    private double c1 = Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*1.0 * 1.0 / 16.0);
    private double c2 = Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*2.0 * 1.0 / 16.0);
    private double c3 = Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*3.0 * 1.0 / 16.0);
    private double c4 = Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*5.0 * 1.0 / 16.0);
    private double c5 = Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*6.0 * 1.0 / 16.0);
    private double c6 = Math.Sqrt(1.0/4.0) * 1.0 * Math.Cos(Math.PI*7.0 * 1.0 / 16.0);
    
    public int[] D1ForwardBut(int[] i)
    {
        var r = new double[8];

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
        
        return r.Select(c => (int) Math.Round(c * 64.0)).ToArray();
    }

    public void Inverse(Span2D<int> input, Span2D<byte> output)
    {
        throw new NotImplementedException();
    }
}