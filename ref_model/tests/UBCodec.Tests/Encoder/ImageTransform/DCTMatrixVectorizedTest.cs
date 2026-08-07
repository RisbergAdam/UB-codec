using UBCodec.Core.Encoder.ImageTransform;

namespace UBCodec.Tests.Encoder.ImageTransform;

public class DCTMatrixVectorizedTest
{
    [Test]
    public void Forward_MatchesScalarReference()
    {
        var vec = new DCTMatrixVectorized();
        var @ref = new DCTMatrix();

        var rng = new Random(1234);
        for (int trial = 0; trial < 1000; trial++)
        {
            byte[,] data = new byte[8, 8];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                data[x, y] = (byte)rng.Next(0, 256);

            var outVec = new int[8, 8];
            var outRef = new int[8, 8];

            vec.Forward(data, outVec);
            @ref.Forward(data, outRef);

            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                Assert.That(outVec[x, y], Is.EqualTo(outRef[x, y]),
                    $"Forward mismatch at ({x},{y}) trial {trial}");
            }
        }
    }

    [Test]
    public void Inverse_MatchesScalarReference()
    {
        var vec = new DCTMatrixVectorized();
        var @ref = new DCTMatrix();

        var rng = new Random(99);
        for (int trial = 0; trial < 1000; trial++)
        {
            int[,] data = new int[8, 8];
            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                data[x, y] = rng.Next(-5000, 5000);

            var outVec = new byte[8, 8];
            var outRef = new byte[8, 8];

            vec.Inverse(data, outVec);
            @ref.Inverse(data, outRef);

            for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
            {
                Assert.That(outVec[x, y], Is.EqualTo(outRef[x, y]),
                    $"Inverse mismatch at ({x},{y}) trial {trial}");
            }
        }
    }
}
