using System.Diagnostics;
using System.Drawing;
using CommunityToolkit.HighPerformance;
using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Utils;
using static UBCodec.Core.Utils.EncoderLog;

namespace UBCodec.Core.Encoder;

public struct DataRegion<T>
{
    public T[,] Data;
    public int Width;
    public int Height;
}


public readonly record struct FrameInfo(int FrameSeq, MotionVector BaseMotionVector);

public readonly record struct BlockResult(
    MotionVector MotionVector,
    int Bits
);

public class EncoderCore(CodecConfig config)
{
    private byte[,] _YBufferPrev = new byte[0,0];
    private byte[,] _CoBufferPrev = new byte[0,0];
    private byte[,] _CgBufferPrev = new byte[0,0];
    
    private byte[,] _YBuffer = new byte[0,0];
    private byte[,] _CoBuffer = new byte[0,0];
    private byte[,] _CgBuffer = new byte[0,0];
    
    private byte[,] _workmem1 = new byte[0,0];
    private int[,] _workmem2 = new int[0,0];
    
    private DataRegion<int> _lumaRegion;
    private DataRegion<int> _chromaRegion;
    
    public Rectangle Region;
    
    private FrameInfo _frameInfo;
    
    public void BeginFrame(int frameSeq, MotionVector baseMotion)
    {
        _frameInfo = new FrameInfo(frameSeq, baseMotion);
    }

    private int _rows = 0;
    private int _cols = 0;
    
    private MotionCompensation _MC = new();

    int[,] QIntra =
    {
        { 16, 11, 10, 16, 24, 40, 51, 61 },
        { 12, 12, 14, 19, 26, 58, 60, 55 },
        { 14, 13, 16, 24, 40, 57, 69, 56 },
        { 14, 17, 22, 29, 51, 87, 80, 62 },
        { 18, 22, 37, 56, 68, 109, 103, 77 },
        { 24, 35, 55, 64, 81, 104, 113, 92 },
        { 49, 64, 78, 87, 103, 121, 120, 101 },
        { 72, 92, 95, 98, 112, 100, 103, 99 },
    };

    int[,] QInter =
    {
        { 16, 16, 16, 16, 24, 40, 51, 61 },
        { 16, 16, 16, 19, 26, 40, 51, 55 },
        { 16, 16, 16, 24, 40, 51, 51, 56 },
        { 16, 19, 22, 29, 40, 51, 56, 56 },
        { 24, 26, 37, 40, 51, 56, 56, 56 },
        { 40, 40, 40, 40, 56, 56, 56, 56 },
        { 51, 51, 51, 56, 56, 56, 56, 56 },
        { 61, 55, 56, 56, 56, 56, 56, 56 },
    };
    
    public void LoadBlock(PlanarImage prev, PlanarImage curr, Rectangle region)
    {
        using var _ = FlameRecorder.Scope("encoder_loadBlock");
        
        Region = region;
        _rows = curr.Height / Region.Height;
        _cols = curr.Width / Region.Width;

        var searchWindowSize = config.BlockSize + config.ReferenceBlockPadding * 2;
        var blockSize = config.BlockSize;
        var D = config.UVDownsample;
        var chromaBlockSize = blockSize / D;
        var chromaWindowSize = searchWindowSize / D;
        
        EnsureBuffer(ref _YBuffer, blockSize);
        EnsureBuffer(ref _CoBuffer, chromaBlockSize);
        EnsureBuffer(ref _CgBuffer, chromaBlockSize);
        EnsureBuffer(ref _YBufferPrev, searchWindowSize);
        EnsureBuffer(ref _CoBufferPrev, chromaWindowSize);
        EnsureBuffer(ref _CgBufferPrev, chromaWindowSize);
        EnsureBuffer(ref _workmem1, blockSize);
        EnsureBuffer(ref _workmem2, blockSize);
        
        _lumaRegion = new DataRegion<int>
        {
            Data = _workmem2,
            Width = blockSize,
            Height = blockSize,
        };
        _chromaRegion = new DataRegion<int>
        {
            Data = _workmem2,
            Width = chromaBlockSize,
            Height = chromaBlockSize,
        };

        for (var x = 0; x < blockSize; x++)
            CopyRun(curr.LBuffer, (region.X + x) * curr.Height + region.Y, _YBuffer, x * blockSize, blockSize);
        
        var chromaRegionX = region.X / D;
        var chromaRegionY = region.Y / D;
        var chromaHeight = curr.Height / D;
        for (var x = 0; x < chromaBlockSize; x++)
        {
            var srcIdx = (chromaRegionX + x) * chromaHeight + chromaRegionY;
            var dstIdx = x * chromaBlockSize;
            CopyRun(curr.C1Buffer, srcIdx, _CoBuffer, dstIdx, chromaBlockSize);
            CopyRun(curr.C2Buffer, srcIdx, _CgBuffer, dstIdx, chromaBlockSize);
        }
        
        // prev search windows may extend past the frame border; use the fast copy
        // only when the whole window is in bounds, else clamp per-pixel like before.
        var winLeft = region.X - config.ReferenceBlockPadding;
        var winTop = region.Y - config.ReferenceBlockPadding;
        if (winLeft >= 0 && winTop >= 0 &&
            winLeft + searchWindowSize <= curr.Width && winTop + searchWindowSize <= curr.Height)
        {
            for (var x = 0; x < searchWindowSize; x++)
                CopyRun(prev.LBuffer, (winLeft + x) * prev.Height + winTop, _YBufferPrev, x * searchWindowSize, searchWindowSize);
        }
        else
        {
            for (var y = 0; y < searchWindowSize; y++)
            for (var x = 0; x < searchWindowSize; x++)
                _YBufferPrev[x, y] = prev.LetL(winLeft + x, winTop + y);
        }

        var chromaWinLeft = winLeft / D;
        var chromaWinTop = winTop / D;
        var chromaPrevWidth = prev.Width / D;
        var chromaPrevHeight = prev.Height / D;
        if (chromaWinLeft >= 0 && chromaWinTop >= 0 &&
            chromaWinLeft + chromaWindowSize <= chromaPrevWidth &&
            chromaWinTop + chromaWindowSize <= chromaPrevHeight)
        {
            for (var x = 0; x < chromaWindowSize; x++)
            {
                var srcIdx = (chromaWinLeft + x) * chromaPrevHeight + chromaWinTop;
                var dstIdx = x * chromaWindowSize;
                CopyRun(prev.C1Buffer, srcIdx, _CoBufferPrev, dstIdx, chromaWindowSize);
                CopyRun(prev.C2Buffer, srcIdx, _CgBufferPrev, dstIdx, chromaWindowSize);
            }
        }
        else
        {
            for (var y = 0; y < chromaWindowSize; y++)
            for (var x = 0; x < chromaWindowSize; x++)
            {
                _CoBufferPrev[x, y] = prev.GetC1(chromaWinLeft + x, chromaWinTop + y);
                _CgBufferPrev[x, y] = prev.GetC2(chromaWinLeft + x, chromaWinTop + y);
            }
        }
    }

    private static void EnsureBuffer(ref byte[,] buf, int size)
    {
        if (buf.GetLength(0) != size || buf.GetLength(1) != size)
            buf = new byte[size, size];
    }

    private static void EnsureBuffer(ref int[,] buf, int size)
    {
        if (buf.GetLength(0) != size || buf.GetLength(1) != size)
            buf = new int[size, size];
    }

    private static void CopyRun(byte[,] src, int srcIdx, byte[,] dst, int dstIdx, int len)
    {
        Array.Copy(src, srcIdx, dst, dstIdx, len);
    }

    private bool IsIntraRefresh()
    {
        if (config.IntraRefreshColumns <= 0) return false;
        
        int colStep = config.IntraRefreshColumns;
        var currCol = (Region.X / Region.Width) / colStep;
        var numGroups = (_cols + colStep - 1) / colStep;
        return currCol == (_frameInfo.FrameSeq % numGroups);
    }
    
    public BlockResult Encode(BitList bitlist)
    {
        using var _ = FlameRecorder.Scope("encoder_encodeBlock");
        
        var startBits = bitlist.Count;
        
        Info($"==== Starting Encode {_frameInfo.FrameSeq} ({Region.X},{Region.Y}) isIntra: {IsIntraRefresh()} ====");
        var blockMotion = config.EstimateMotion
            ? config.MotionEstimator.Estimate(_YBufferPrev, _YBuffer)
            : new MotionEstimation.MotionVector
            {
                X = config.ReferenceBlockPadding,
                Y = config.ReferenceBlockPadding
            };
        
        // Info($"block motion: {blockMotion.X - config.ReferenceBlockPadding} {blockMotion.Y - config.ReferenceBlockPadding} error {blockMotion.Error}");
        var intraRefresh = IsIntraRefresh();
        
        var counterLabel = new BitsLabels
        {
            FrameIndex = _frameInfo.FrameSeq,
            BlockX = Region.X,
            BlockY = Region.Y,
        };
        
        WriteBlockHeader(bitlist, blockMotion);
        config.BitsCounter.Increment(bitlist.GetSegmentBits(), counterLabel.WithCategory(BitsCategory.MV));
        
        // Y-channel
        config.BlockCounter.SetLabelMapper(label =>
            label with
            {
                FrameIndex = _frameInfo.FrameSeq,
                Channel = "luma"
            });
        
        Debug("- Coding Y");
        ComputeResidual(_YBuffer, _YBufferPrev, 1, blockMotion, output: _workmem1, intraRefresh);
        Forward(config.BlockSize, _workmem1, _workmem2);
        QuantizeCoefficients(config.BlockSize, _workmem2, intraRefresh, false);
        config.Coder.Encode(config, _lumaRegion, output: bitlist);
        config.BitsCounter.Increment(bitlist.GetSegmentBits(), counterLabel.WithCategory(BitsCategory.Luma));
        
        // Co-channel
        config.BlockCounter.SetLabelMapper(label =>
            label with
            {
                FrameIndex = _frameInfo.FrameSeq,
                Channel = "chroma1"
            });
        
        Debug("- Coding Co");
        ComputeResidual(_CoBuffer, _CoBufferPrev, config.UVDownsample, blockMotion, output: _workmem1, intraRefresh);
        Forward(config.BlockSize/config.UVDownsample, _workmem1, _workmem2);
        QuantizeCoefficients(config.BlockSize/config.UVDownsample, _workmem2, intraRefresh, true);
        config.Coder.Encode(config, _chromaRegion, output: bitlist);
        config.BitsCounter.Increment(bitlist.GetSegmentBits(), counterLabel.WithCategory(BitsCategory.Chroma1));
        
        // Cg-channel
        config.BlockCounter.SetLabelMapper(label =>
            label with
            {
                FrameIndex = _frameInfo.FrameSeq,
                Channel = "chroma2"
            });
        
        Debug("- Coding Cg");
        ComputeResidual(_CgBuffer, _CgBufferPrev, config.UVDownsample, blockMotion, output: _workmem1, intraRefresh);
        Forward(config.BlockSize/config.UVDownsample, _workmem1, _workmem2);
        QuantizeCoefficients(config.BlockSize/config.UVDownsample, _workmem2, intraRefresh, true);
        config.Coder.Encode(config, _chromaRegion, output: bitlist);
        config.BitsCounter.Increment(bitlist.GetSegmentBits(), counterLabel.WithCategory(BitsCategory.Chroma2));
        
        return new BlockResult
        {
            MotionVector = blockMotion,
            Bits = bitlist.Count - startBits,
        };
    }

    public void Decode(BitList bits, PlanarImage prev, PlanarImage curr)
    {
        var blockMotion = ReadBlockHeader(bits);
        LoadBlock(prev, curr, Region);
        var intraRefresh = IsIntraRefresh();

        // Y-channel
        config.Coder.Decode(config, bits, _lumaRegion);
        QuantizeCoefficients(config.BlockSize, _workmem2, intraRefresh, false, inverse:true);
        Inverse(config.BlockSize, _workmem2, _workmem1);
        ApplyResidual(_YBufferPrev, _YBuffer, 1, blockMotion, intraRefresh);
        
        // Co-channel
        config.Coder.Decode(config, bits, _chromaRegion);
        QuantizeCoefficients(config.BlockSize/config.UVDownsample, _workmem2, intraRefresh, true, inverse:true);
        Inverse(config.BlockSize/config.UVDownsample, _workmem2, _workmem1);
        ApplyResidual(_CoBufferPrev, _CoBuffer, config.UVDownsample, blockMotion, intraRefresh);
        
        // Cg-channel
        config.Coder.Decode(config, bits, _chromaRegion);
        QuantizeCoefficients(config.BlockSize/config.UVDownsample, _workmem2, intraRefresh, true, inverse:true);
        Inverse(config.BlockSize/config.UVDownsample, _workmem2, _workmem1);
        ApplyResidual(_CgBufferPrev, _CgBuffer, config.UVDownsample, blockMotion, intraRefresh);

        StoreBlock(curr);
    }

    private void StoreBlock(PlanarImage target)
    {
        using var _ = FlameRecorder.Scope("encoder_storeBlock");
        var D = config.UVDownsample;

        for (var y = 0; y < config.BlockSize; y++)
        for (var x = 0; x < config.BlockSize; x++)
        {
            var sx = x + Region.X;
            var sy = y + Region.Y;
            target.LBuffer[sx, sy] = _YBuffer[x, y];
        }

        for (var y = 0; y < config.BlockSize / D; y++)
        for (var x = 0; x < config.BlockSize / D; x++)
        {
            var sx = x + Region.X / D;
            var sy = y + Region.Y / D;
            target.C1Buffer[sx, sy] = _CoBuffer[x, y];
            target.C2Buffer[sx, sy] = _CgBuffer[x, y];
        }
    }

    /// <summary>
    /// Converts an estimator position (pixel coordinate inside the padded search window)
    /// into a coded motion vector in quarter-pixel units, relative to the block center.
    /// </summary>
    private (int, int) QuantizeMotion(MotionVector motionVector)
    {
        return (
            (int)Math.Round(motionVector.X * 4f),
            (int)Math.Round(motionVector.Y * 4f));
    }

    /// <summary>
    /// Converts a coded motion vector back into the estimator's search-window position.
    /// </summary>
    private MotionVector DequantizeMotion((int, int) motion)
    {
        return new MotionVector
        {
            X = motion.Item1 / 4f,
            Y = motion.Item2 / 4f,
        };
    }

    /// <summary>
    /// Writes the block motion header and returns the motion that the decoder will
    /// reconstruct for this block.
    /// </summary>
    private void WriteBlockHeader(BitList stream, MotionVector motionVector)
    {
        if (!config.EstimateMotion)
        {
            return;
        }

        var (deltaX, deltaY) = QuantizeMotion(motionVector - _frameInfo.BaseMotionVector);
        
        config.MVCounter.Increment(1, new()
        {
            FrameIndex = _frameInfo.FrameSeq,
            X = deltaX,
            Y = deltaY,
        });
        
        // Info($"Write block motion: {codedMotion.X} {codedMotion.Y}");
        
        
        if (deltaX == 0 && deltaY == 0)
        {
            stream.AddBit(0);
            config.BlockCounter.Increment(1, new BlockLabels()
            {
                FrameIndex = _frameInfo.FrameSeq,
                Category = BlockCategory.ZeroMV,
                Channel = "all"
            });
        } else {
            stream.AddBit(1);
            stream.WriteGR(deltaX, config.MotionVecK);
            stream.WriteGR(deltaY, config.MotionVecK);
        }
    }

    private MotionVector ReadBlockHeader(BitList reader)
    {
        if (!config.EstimateMotion)
        {
            return _frameInfo.BaseMotionVector;
        }

        var deltaX = 0;
        var deltaY = 0;

        if (reader.ReadBit() == 1)
        {
            deltaX = reader.ReadGR(config.MotionVecK);
            deltaY = reader.ReadGR(config.MotionVecK);
        }

        return DequantizeMotion((deltaX, deltaY)) + _frameInfo.BaseMotionVector;
    }

    private float ComputeResidual(byte[,] block, byte[,] blockPrev, int downsample, MotionEstimation.MotionVector blockMotionVector, byte[,] output, bool intraRefresh)
    {
        using var _ = FlameRecorder.Scope();
        
        var blockSize = block.GetLength(0);
        
        if (downsample > 1)
        {
            using var s = FlameRecorder.Scope("Crop_round");
            blockPrev = config.Sampler.Crop(blockPrev, 
                (float) (blockMotionVector.X / downsample), 
                (float) (blockMotionVector.Y / downsample),
                blockSize);
        }
        else
        {
            using var s = FlameRecorder.Scope("Crop_full");
            blockPrev = config.Sampler.Crop(blockPrev, 
                blockMotionVector.X, 
                blockMotionVector.Y,
                blockSize);
        }
            
        var sad = 0f;
        
        using (FlameRecorder.Scope("ComputeResidual_Diff"))
        {
            for (var y = 0; y < blockSize; y++)
            for (var x = 0; x < blockSize; x++)
            {
                if (intraRefresh)
                {
                    output[x, y] = block[x, y];
                    sad += block[x, y];
                }
                else
                {
                    var currValue =  block[x, y];
                    var prevValue = blockPrev[x, y];
                    // var residual = currValue - (prevValue - (prevValue >> 3));
                    var residual = currValue - prevValue;
                    sad += Math.Abs(residual);
                    output[x, y] = MathUtils.BClamp(residual + 127);
                }
            }
        }

        sad /= (blockSize * blockSize);
        
        Debug($"residual SAD: {sad}");

        return sad;
    }

    private void ApplyResidual(byte[,] blockPrev, byte[,] block, int downsample, MotionEstimation.MotionVector blockMotionVector, bool intraRefresh)
    {
        using var _ = FlameRecorder.Scope();
        var blockSize = block.GetLength(0);
        
        if (downsample > 1)
        {
            using var s = FlameRecorder.Scope("Crop_round");
            blockPrev = config.Sampler.Crop(blockPrev, 
                (float) Math.Round(blockMotionVector.X / downsample), 
                (float) Math.Round(blockMotionVector.Y / downsample),
                blockSize);
        }
        else
        {
            using var s = FlameRecorder.Scope("Crop_full");
            blockPrev = config.Sampler.Crop(blockPrev, 
                blockMotionVector.X, 
                blockMotionVector.Y,
                blockSize);
        }
        
        for (var y = 0; y < blockSize; y++)
        for (var x = 0; x < blockSize; x++)
        {
            if (intraRefresh)
            {
                block[x, y] = _workmem1[x, y];
            }
            else
            {
                var prevValue = blockPrev[x, y];
                var residual = _workmem1[x, y] - 127;
                // block[x, y] = MathUtils.BClamp(residual + (prevValue - (prevValue >> 3)));
                block[x, y] = MathUtils.BClamp(residual + prevValue);
            }
        }
    }
    
    private void Forward(int blockSize, byte[,] input, int[,] output)
    {
        using var _ = FlameRecorder.Scope("encoder_dctForward");
        var subBlocks = blockSize / 8;
        for (var yb = 0; yb < subBlocks; yb++)
        for (var xb = 0; xb < subBlocks; xb++)
        {
            var inp = input.AsSpan2D().Slice(xb * 8, yb * 8, 8, 8);
            var outp = output.AsSpan2D().Slice(xb * 8, yb * 8, 8, 8);
            config.DCT.Forward(inp, outp);
        }
    }

    private void Inverse(int blockSize, int[,] input, byte[,] output)
    {
        using var _ = FlameRecorder.Scope("encoder_dctInverse");
        var subBlocks = blockSize / 8;
        for (var yb = 0; yb < subBlocks; yb++)
        for (var xb = 0; xb < subBlocks; xb++)
        {
            var inp = input.AsSpan2D().Slice(xb * 8, yb * 8, 8, 8);
            var outp = output.AsSpan2D().Slice(xb * 8, yb * 8, 8, 8);
            config.DCT.Inverse(inp, outp);
        }
    }

    private void QuantizeCoefficients(int blockSize, int[,] workmem, bool intraRefresh, bool isChroma, bool inverse = false)
    {
        using var _ = FlameRecorder.Scope();
        var Q = intraRefresh ? QIntra : QInter;
        var quality = intraRefresh ? config.IntraQuality : config.InterQuality;
        if (isChroma) quality = Math.Max(1, quality - 1);
        
        var subBlocks = blockSize / 8;
        
        for (var yb = 0; yb < subBlocks; yb++)
        for (var xb = 0; xb < subBlocks; xb++)
        {
            for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
            {
                int q = Math.Max(1, Q[x, y] * 3 / quality);
                
                if (inverse)
                {
                    int v = workmem[x + 8 * xb, y + 8 * yb];
                    if (v != 0)
                    {
                        int sign = Math.Sign(v);
                        workmem[x + 8*xb, y + 8*yb] = v * q + sign * (q / 3);
                    }
                }
                else
                {
                    workmem[x + 8*xb, y + 8*yb] /= q;
                    if (Math.Abs(workmem[x + 8 * xb, y + 8 * yb]) <= config.QuantDropoff)
                    {
                        workmem[x + 8 * xb, y + 8 * yb] = 0;
                    }
                }
            }
        }
    }
}