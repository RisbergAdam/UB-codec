using CommunityToolkit.HighPerformance;
using UBCodec.Core.Encoder;
using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Encoder.Sampling;
using UBCodec.Core.Utils;
using UBCodec.Tests.Util;

namespace UBCodec.Tests.Encoder.MotionEstimation;

public class MotionEstimationTest : IntegrationTest
{
    private static string _root = Path.GetFullPath("../../../../..");
    
    [Test]
    public void SubPixelMotionTest()
    {
        var image = PlanarImage.FromBitmap(ImageUtils.ReadPng(Path.Join(_root, "resources", "drone_frame.png")));
        var sampler = new SubpixelSampler();
        
        var bigRegion = sampler.Crop(image, 910, 480, 64);
        var smallRegion = sampler.Crop(bigRegion, 14.5f, 17f, 32);
        
        var estimator1 = new IntegerMotionRef();
        var estimator2 = new SubPixelMotionLK { IntegerEstimator = new DiamondMotionVec2() };
        
        Console.WriteLine(estimator1.Estimate(bigRegion.LBuffer, smallRegion.LBuffer));
        Console.WriteLine(estimator2.Estimate(bigRegion.LBuffer, smallRegion.LBuffer));
    }
    
    [Test]
    public async Task SubPixelMotionTwoFramesGroundTruthTest()
    {
        int blockSize = 32;
        
        var files = await Ffmpeg.SplitVideo(filter => filter
            .WithInput(Path.Join(_root, "resources", "drone.mp4"))
            .WithOutputFolder(_artifacts)
            .MaxFrames(2)
            .SkipFrames(200)
            .BlockAlign(blockSize));

        var prevFrame = PlanarImage.FromBitmap(ImageUtils.ReadPng(files[0]));
        var currFrame = PlanarImage.FromBitmap(ImageUtils.ReadPng(files[1]));

        /*var motionRef = new SubPixelMotionRef()
        {
            IntegerEstimator = new IntegerMotionRef(),
        };*/
        // var motionRef = new DiamondMotionVec2();
        var motionRef = new IntegerMotionVec();

        var motionTest = new SubPixelMotionLK()
        {
            IntegerEstimator = new DiamondMotionVec2(),
        };

        var sampler = new SubpixelSampler();
        
        var MC = new MotionCompensation();

        var tmp = new byte[blockSize, blockSize];

        int searchPadding = 32;
        int searchSize = blockSize + searchPadding*2;
        
        var xBlocks = (prevFrame.Width - searchPadding) / blockSize;
        var yBlocks = (prevFrame.Height - searchPadding) / blockSize;

        var correctBlocks = 0;
        
        var refSADs = new List<float>();
        
        var testSADs = new List<float>();
        
        for (int yb = 0; yb < yBlocks; yb++)
        for (int xb = 0; xb < xBlocks; xb++)
        {
            int searchX = xb * blockSize;
            int searchY = yb * blockSize;
            
            // if (searchX != 768 || searchY != 960) continue;

            var referenceRegion = sampler.Crop(prevFrame, searchX, searchY, searchSize);
            
            var targetBlock = sampler.Crop(currFrame, searchX + searchPadding, searchY + searchPadding, blockSize);
            
            var mRef = motionRef.Estimate(referenceRegion.LBuffer, targetBlock.LBuffer).Motion;
            var mRefSAD = MC.ComputeResidual(referenceRegion.LBuffer, targetBlock.LBuffer, mRef, tmp);
            
            var mTest = motionTest.Estimate(referenceRegion.LBuffer, targetBlock.LBuffer).Motion;
            var mTestSAD = MC.ComputeResidual(referenceRegion.LBuffer, targetBlock.LBuffer, mTest, tmp);
            
            refSADs.Add(mRefSAD);
            testSADs.Add(mTestSAD);
            
            TestContext.Progress.WriteLine($"--- Search region {searchX}, {searchY} ({yb*xBlocks+xb}/{xBlocks*yBlocks}) ---");
            TestContext.Progress.WriteLine($"Reference position: {mRef.X - searchPadding}, {mRef.Y - searchPadding}, error: {mRefSAD}");
            TestContext.Progress.WriteLine($"Test position: {mTest.X - searchPadding}, {mTest.Y - searchPadding}, error: {mTestSAD}");

            if (FloatEqual(mRef.X, mTest.X) && FloatEqual(mRef.Y, mTest.Y))
            {
                correctBlocks++;
            }
            else
            {
                TestContext.Progress.WriteLine("Position diff");
            }
        }
        
        Console.WriteLine($"Correct blocks: {correctBlocks}/{xBlocks*yBlocks}, avg ref SAD: {refSADs.Average()}, avg test SAD: {testSADs.Average()}");
    }
    
    private bool FloatEqual(float a, float b) => Math.Abs(a - b) < 0.001;
    
    [Test]
    public void DiamondSearchFindsKnownOffset()
    {
        // Use a single Gaussian blob: a smooth, unimodal source (one minimum, no
        // periodicity), so the SAD surface has a single basin that a greedy
        // diamond search can descend to the global optimum. This is the case the
        // heuristic is designed to handle. (Random noise or periodic content
        // produces a needle-like / multi-modal SAD surface that no greedy search
        // can traverse — that is inherent to the heuristic, not a bug.)
        var sourceBuffer = new byte[64, 64];
        for (int x = 0; x < 64; x++)
        for (int y = 0; y < 64; y++)
        {
            double d2 = (x - 30) * (x - 30) + (y - 30) * (y - 30);
            sourceBuffer[x, y] = (byte)(150.0 * Math.Exp(-d2 / 200.0));
        }

        // Template is an exact copy of a 16x16 region of the blob at a known offset.
        int offX = 10;
        int offY = 12;
        var templateBuffer = new byte[16, 16];
        for (int x = 0; x < 16; x++)
        for (int y = 0; y < 16; y++)
            templateBuffer[x, y] = sourceBuffer[offX + x, offY + y];

        var source = new Span2D<byte>(sourceBuffer);
        var template = new Span2D<byte>(templateBuffer);

        var refEstimate = new IntegerMotionRef().Estimate(source, template);
        var vecEstimate = new DiamondMotionVec2().Estimate(source, template);

        // Exhaustive ref finds the exact offset (SAD = 0 there).
        Assert.That(refEstimate.Motion.X, Is.EqualTo(offX));
        Assert.That(refEstimate.Motion.Y, Is.EqualTo(offY));

        // On a unimodal surface the greedy diamond should descend to the same
        // unique, zero-error optimum.
        Assert.That(vecEstimate.Motion.X, Is.EqualTo(offX).Within(1));
        Assert.That(vecEstimate.Motion.Y, Is.EqualTo(offY).Within(1));
        Assert.That(vecEstimate.Error, Is.LessThanOrEqualTo(refEstimate.Error + 0.001f));
    }

    [Test]
    public async Task ReferenceTest()
    {
        var sampler = new SubpixelSampler();
        
        var frame1 = PlanarImage.FromBitmap(ImageUtils.BlockResize(ImageUtils.ReadPng(await Ffmpeg.ExtractFrameAsync(
            Path.Join(_root, "resources", "drone.mp4"), 0, 
            Path.Join(_root, "artifacts", "frame1.png"))), 32), 1);

        var frame2 = PlanarImage.FromBitmap(ImageUtils.BlockResize(ImageUtils.ReadPng(await Ffmpeg.ExtractFrameAsync(
            Path.Join(_root, "resources", "drone.mp4"), 1,
            Path.Join(_root, "artifacts", "frame2.png"))), 32), 1);

        var xBlocks = frame1.Width / 32;
        var yBlocks = frame1.Height / 32;
        
        var estimator1 = new IntegerMotionRef();
        var estimator2 = new DiamondMotionVec();

        double sumE1 = 0, sumE2 = 0;

        void EvaluateBlock(int xb, int yb)
        {
            var bigRegion = sampler.Crop(frame1, xb * 32 - 16, yb * 32 - 16, 64);
            var smallRegion = sampler.Crop(frame2, xb * 32, yb * 32, 32);

            var e1 = estimator1.Estimate(bigRegion.LBuffer, smallRegion.LBuffer);
            var e2 = estimator2.Estimate(bigRegion.LBuffer, smallRegion.LBuffer);

            sumE1 += e1.Error;
            sumE2 += e2.Error;
        }

        for (var xb = 1; xb < xBlocks - 1; xb++)
        for (var yb = 1; yb < yBlocks - 1; yb++)
        {
            EvaluateBlock(xb, yb);
        }
        
        Assert.That(sumE2 / sumE1, Is.LessThanOrEqualTo(1.35));
    }
}