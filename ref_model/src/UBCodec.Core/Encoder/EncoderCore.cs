using System.Diagnostics;
using System.Drawing;
using CommunityToolkit.HighPerformance;
using UBCodec.Core.Encoder.ImageTransform;
using UBCodec.Core.Encoder.MotionEstimation;
using UBCodec.Core.Encoder.Sampling;
using UBCodec.Core.Utils;
using static UBCodec.Core.Utils.EncoderLog;

namespace UBCodec.Core.Encoder;

public class CodecConfig
{
    public int InterQuality { get; set; } = 1;
    
    public int IntraQuality { get; set; } = 1;
    
    public int IntraRefreshColumns { get;  set; } = 1;
    
    public int UVDownsample { get; set; } = 2;

    public int QuantDropoff { get; set; } = 0;
    
    public int BlockSize { get; set; }
    
    public int ReferenceBlockPadding { get; set; }

    public IMotionEstimator MotionEstimator { get; set; }
    
    public ITransform8X8 DCT { get; set; }
    
    public ISampler Sampler { get; set; }
    
    public ICoder Coder { get; set; }
    
    public bool EstimateMotion { get;  set; } = true;

    public int MotionVecK { get; set; } = 4;
    
    public LogLevel LogLevel { get; set; } = LogLevel.Info;
    
    public static CodecConfig DefaultConfig() => new()
    {
        UVDownsample = 2,
        BlockSize = 16,
        ReferenceBlockPadding = 32,
        EstimateMotion = true,
        MotionEstimator = new SubPixelMotionLK
        {
            IntegerEstimator = new DiamondMotionVec2()
        },
        DCT = new ButterflyTransform(),
        Sampler = new SubpixelSampler(),
        Coder = new GolombRiceCoder()
        {
            GolombCoefCount = 4,
            GolombCoef = 4,
            GolombZeroRun = 2,
        },
        LogLevel = LogLevel.Off,
    };
}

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
    
    public Rectangle Region;

    private int _rows = 0;
    private int _cols = 0;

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

    private bool IsIntraRefresh(int frameSeq)
    {
        if (config.IntraRefreshColumns <= 0) return false;
        
        int colStep = config.IntraRefreshColumns;
        var currCol = (Region.X / Region.Width) / colStep;
        var numGroups = (_cols + colStep - 1) / colStep;
        return currCol == (frameSeq % numGroups);
    }
    
    public void Encode(ByteStreamWriter byteStream, int frameSeq)
    {
        using var _ = FlameRecorder.Scope("encoder_encodeBlock");
        
        Info($"==== Starting Encode {frameSeq} ({Region.X},{Region.Y}) ====");
        var blockMotion = config.EstimateMotion
            ? config.MotionEstimator.Estimate(_YBufferPrev, _YBuffer)
            : new EstimatedMotion
            {
                X = config.ReferenceBlockPadding,
                Y = config.ReferenceBlockPadding
            };
        Info($"block motion: {blockMotion.X - config.ReferenceBlockPadding} {blockMotion.Y - config.ReferenceBlockPadding} error {blockMotion.Error}");
        var intraRefresh = IsIntraRefresh(frameSeq);
        
        var bitlist = new BitList();
        
        WriteBlockHeader(bitlist, blockMotion);
        var l0 = bitlist.Count;
        
        // Y-channel
        ComputeResidual(_YBuffer, _YBufferPrev, 1, blockMotion, output: _workmem1, intraRefresh);
        Forward(config.BlockSize, _workmem1, _workmem2);
        QuantizeCoefficients(config.BlockSize, _workmem2, intraRefresh, false);
        Debug("- Coding Y");
        config.Coder.Encode(config.BlockSize, _workmem2, output: bitlist);
        
        var l1 = bitlist.Count;
        
        // Co-channel
        ComputeResidual(_CoBuffer, _CoBufferPrev, config.UVDownsample, blockMotion, output: _workmem1, intraRefresh);
        Forward(config.BlockSize/config.UVDownsample, _workmem1, _workmem2);
        QuantizeCoefficients(config.BlockSize/config.UVDownsample, _workmem2, intraRefresh, true);
        Debug("- Coding Co");
        config.Coder.Encode(config.BlockSize/config.UVDownsample, _workmem2, output: bitlist);
        
        var l2 = bitlist.Count;
        
        // Cg-channel
        ComputeResidual(_CgBuffer, _CgBufferPrev, config.UVDownsample, blockMotion, output: _workmem1, intraRefresh);
        Forward(config.BlockSize/config.UVDownsample, _workmem1, _workmem2);
        QuantizeCoefficients(config.BlockSize/config.UVDownsample, _workmem2, intraRefresh, true);
        Debug("- Coding Cg");
        config.Coder.Encode(config.BlockSize/config.UVDownsample, _workmem2, output: bitlist);
        
        var l3 = bitlist.Count;
        
        var arr = bitlist.GetArray();
        var writeSizeBytes = Math.Ceiling(arr.Count / 8f) + 1f;

        var vecBits = l0;
        var yBits = l1 - l0;
        var coBits = l2 - l1;
        var cgBits = l3 - l2;

        var vecSize = vecBits / 8f / writeSizeBytes;
        var ySize = yBits / 8f / writeSizeBytes;
        var coSize = coBits / 8f / writeSizeBytes;
        var cgSize = cgBits / 8f / writeSizeBytes;
        var overhead = (writeSizeBytes - l3/8f) / writeSizeBytes;
        
        Info($"Block bits ratios");
        Info($"vecBits: {vecBits} yBits: {yBits} coBits: {coBits} cgBits: {cgBits}, writeBytes: {writeSizeBytes}");
        Info($"- vec: {vecSize*100.0:F2}%");
        Info($"- y: {ySize*100.0:F2}%");
        Info($"- co: {coSize*100.0:F2}%");
        Info($"- cg: {cgSize*100.0:F2}%");
        Info($"- overhead: {overhead*100.0:F2}%");
        
        using (FlameRecorder.Scope("encoder_writeBitArray"))
        {
            byteStream.WriteBitArray(arr, small:true);
        }
    }

    public void Decode(ByteStreamReader byteStream, PlanarImage prev, PlanarImage curr, int frameSeq)
    {
        var bits = BitList.FromArray(byteStream.ReadBitArray(small:true));
        
        var blockMotion = ReadBlockHeader(bits);
        LoadBlock(prev, curr, Region);
        var intraRefresh = IsIntraRefresh(frameSeq);
        
        // Y-channel
        config.Coder.Decode(config.BlockSize, bits, _workmem2);
        QuantizeCoefficients(config.BlockSize, _workmem2, intraRefresh, false, inverse:true);
        Inverse(config.BlockSize, _workmem2, _workmem1);
        ApplyResidual(_YBufferPrev, _YBuffer, 1, blockMotion, intraRefresh);
        
        // Co-channel
        config.Coder.Decode(config.BlockSize/config.UVDownsample, bits, _workmem2);
        QuantizeCoefficients(config.BlockSize/config.UVDownsample, _workmem2, intraRefresh, true, inverse:true);
        Inverse(config.BlockSize/config.UVDownsample, _workmem2, _workmem1);
        ApplyResidual(_CoBufferPrev, _CoBuffer, config.UVDownsample, blockMotion, intraRefresh);
        
        // Cg-channel
        config.Coder.Decode(config.BlockSize/config.UVDownsample, bits, _workmem2);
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

    private void WriteBlockHeader(BitList stream, EstimatedMotion me)
    {
        var xm = (int)((me.X - config.ReferenceBlockPadding) * 4f);
        var ym = (int)((me.Y - config.ReferenceBlockPadding) * 4f);
        
        // Info($"Write block motion: {xm} {ym}");
        
        if (config.EstimateMotion)
        {
            stream.WriteGR(xm, config.MotionVecK);
            stream.WriteGR(ym, config.MotionVecK);
        }
    }

    private EstimatedMotion ReadBlockHeader(BitList reader)
    {
        if (!config.EstimateMotion)
        {
            return new EstimatedMotion
            {
                X = config.ReferenceBlockPadding,
                Y = config.ReferenceBlockPadding
            };
        }

        var xm = reader.ReadGR(config.MotionVecK);
        var ym = reader.ReadGR(config.MotionVecK);
        
        // Info($"read block motion for {Region.X} {Region.Y}: {xm} {ym}");

        return new EstimatedMotion
        {
            X = xm / 4f + config.ReferenceBlockPadding,
            Y = ym / 4f + config.ReferenceBlockPadding
        };
    }

    private void ComputeResidual(byte[,] block, byte[,] blockPrev, int downsample, EstimatedMotion blockMotion, byte[,] output, bool intraRefresh)
    {
        using var _ = FlameRecorder.Scope();
        
        var blockSize = block.GetLength(0);
        
        if (downsample > 1)
        {
            using var s = FlameRecorder.Scope("Crop_round");
            blockPrev = config.Sampler.Crop(blockPrev, 
                (float) Math.Round(blockMotion.X / downsample), 
                (float) Math.Round(blockMotion.Y / downsample),
                blockSize);
        }
        else
        {
            using var s = FlameRecorder.Scope("Crop_full");
            blockPrev = config.Sampler.Crop(blockPrev, 
                blockMotion.X, 
                blockMotion.Y,
                blockSize);
        }
            
        // var sad = 0;
        
        using (FlameRecorder.Scope("ComputeResidual_Diff"))
        {
            for (var y = 0; y < blockSize; y++)
            for (var x = 0; x < blockSize; x++)
            {
                if (intraRefresh)
                {
                    output[x, y] = block[x, y];
                }
                else
                {
                    var currValue =  block[x, y];
                    var prevValue = blockPrev[x, y];
                    // var residual = currValue - (prevValue - (prevValue >> 3));
                    var residual = currValue - prevValue;
                    // sad += Math.Abs(residual);
                    output[x, y] = MathUtils.BClamp(residual + 127);
                }
            }
        }
        
        // Debug($"residual SAD: {sad}");
    }

    private void ApplyResidual(byte[,] blockPrev, byte[,] block, int downsample, EstimatedMotion blockMotion, bool intraRefresh)
    {
        using var _ = FlameRecorder.Scope();
        var blockSize = block.GetLength(0);
        
        if (downsample > 1)
        {
            using var s = FlameRecorder.Scope("Crop_round");
            blockPrev = config.Sampler.Crop(blockPrev, 
                (float) Math.Round(blockMotion.X / downsample), 
                (float) Math.Round(blockMotion.Y / downsample),
                blockSize);
        }
        else
        {
            using var s = FlameRecorder.Scope("Crop_full");
            blockPrev = config.Sampler.Crop(blockPrev, 
                blockMotion.X, 
                blockMotion.Y,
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
                    workmem[x + 8*xb, y + 8*yb] *= q;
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