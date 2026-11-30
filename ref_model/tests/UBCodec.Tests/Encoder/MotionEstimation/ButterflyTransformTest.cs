using CommunityToolkit.HighPerformance;
using UBCodec.Core.Encoder.ImageTransform;

namespace UBCodec.Tests.Encoder.MotionEstimation;

public class ButterflyTransformTest
{
    [Test]
    public void ReferenceTest()
    {
        var t = new ButterflyTransform();
        var tRef = new DCTMatrix();
        
        var input = new byte[8, 8].AsSpan2D();
        input[0, 0] = 100;
        var output = new int[8, 8].AsSpan2D();
            
        PrintMatrix(input.ToArray());
        
        t.Forward(input, output);
        PrintMatrix(output.ToArray());
        
        tRef.Forward(input, output);
        PrintMatrix(output.ToArray());
        
        t.Inverse(output, input);
        PrintMatrix(input.ToArray());
    }

    private void PrintMatrix(int[,] matrix)
    {
        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++)
            {
                Console.Write(matrix[row, col] + ",");
            }
            Console.WriteLine();
        }
        Console.WriteLine();
    }
    
    private void PrintMatrix(byte[,] matrix)
    {
        for (var row = 0; row < 8; row++)
        {
            for (var col = 0; col < 8; col++)
            {
                Console.Write(matrix[row, col] + ",");
            }
            Console.WriteLine();
        }
        Console.WriteLine();
    }
}