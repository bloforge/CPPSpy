using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class AstcDecoder
{
    private const int BlockBytes = 16;
    private const int MaxBlockPixels = 144;
    private const int MaxWeights = 128;
    private const int WeightBufferLength = 2 * MaxWeights + 2 * 12 + 4;
    private const uint ErrorColour = 0xFFFF00FF;

    private static readonly int[] WeightRangeTrits = [0, 0, 0, 3, 0, 5, 3, 0, 0, 0, 5, 3, 0, 5, 3, 0];
    private static readonly int[] WeightRangeLevels = [0, 0, 1, 0, 2, 0, 1, 3, 0, 0, 1, 2, 4, 2, 3, 5];
    private static readonly int[] EndpointRangeTrits = [0, 3, 5, 0, 3, 5, 0, 3, 5, 0, 3, 5, 0, 3, 5, 0, 3, 0, 0];
    private static readonly int[] EndpointRangeLevels = [8, 6, 5, 7, 5, 4, 6, 4, 3, 5, 3, 2, 4, 2, 1, 3, 1, 2, 1];
    private static readonly int[] TritMultiplier = [0, 204, 93, 44, 22, 11, 5];
    private static readonly int[] QuintMultiplier = [0, 113, 54, 26, 13, 6];
    private static readonly int[] TritShift = [0, 2, 4, 5, 7];
    private static readonly int[] QuintShift = [0, 3, 5];
    private static readonly bool[] HdrEndpointModes = [false, false, true, true, false, false, false, true, false, false, false, true, false, false, true, true];

    public static Result<byte[]> Decode(int width, int height, int blockWidth, int blockHeight, ReadOnlySpan<byte> data)
    {
        if (width < 1 || height < 1 || blockWidth < 4 || blockWidth > 12 || blockHeight < 4 || blockHeight > 12)
            return Result<byte[]>.Fail("texture size or astc block size is not valid");
        long blocksX = (width + blockWidth - 1) / blockWidth;
        long blocksY = (height + blockHeight - 1) / blockHeight;
        if (data.Length < blocksX * blocksY * BlockBytes) return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[(long)width * height * 4];
        Span<uint> tile = stackalloc uint[MaxBlockPixels];
        int offset = 0;
        for (int top = 0; top < height; top += blockHeight)
        {
            for (int left = 0; left < width; left += blockWidth)
            {
                DecodeBlock(data.Slice(offset, BlockBytes), blockWidth, blockHeight, tile);
                CopyTile(tile, rgba, width, height, left, top, blockWidth, blockHeight);
                offset += BlockBytes;
            }
        }
        return Result<byte[]>.Ok(rgba);
    }

    private static void CopyTile(ReadOnlySpan<uint> tile, byte[] rgba, int width, int height, int left, int top, int blockWidth, int blockHeight)
    {
        for (int y = 0; y < blockHeight && top + y < height; y++)
        {
            for (int x = 0; x < blockWidth && left + x < width; x++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(rgba.AsSpan(((top + y) * width + left + x) * 4, 4), tile[y * blockWidth + x]);
            }
        }
    }

    private static void DecodeBlock(ReadOnlySpan<byte> block, int blockWidth, int blockHeight, Span<uint> tile)
    {
        int count = blockWidth * blockHeight;
        int mode = block[0] | (block[1] << 8);
        if ((mode & 0x1FF) == 0x1FC)
        {
            uint colour = VoidExtentColour(block);
            tile[..count].Fill(colour);
            return;
        }
        if (((block[0] & 0xC3) == 0xC0 && (block[1] & 1) == 1) || (block[0] & 0xF) == 0)
        {
            tile[..count].Fill(ErrorColour);
            return;
        }
        if (!TryDecodeColours(block, blockWidth, blockHeight, tile)) tile[..count].Fill(ErrorColour);
    }

    private static uint VoidExtentColour(ReadOnlySpan<byte> block)
    {
        if ((block[1] & 2) != 0) return ErrorColour;
        return Pack(block[9], block[11], block[13], block[15]);
    }

    internal static uint Pack(int red, int green, int blue, int alpha) => (uint)(red | green << 8 | blue << 16 | alpha << 24);

    private static bool TryDecodeColours(ReadOnlySpan<byte> block, int blockWidth, int blockHeight, Span<uint> tile)
    {
        if (!TryReadParams(block, blockWidth, blockHeight, out var info)) return false;
        Span<int> endpoints = stackalloc int[32];
        if (!TryDecodeEndpoints(block, ref info, endpoints)) return false;
        Span<int> weights = stackalloc int[2 * MaxBlockPixels];
        if (!TryDecodeWeights(block, ref info, weights)) return false;
        Span<int> partition = stackalloc int[MaxBlockPixels];
        if (info.PartitionCount > 1) SelectPartition(block, ref info, partition);
        ApplyColours(ref info, endpoints, weights, partition, tile);
        return true;
    }

    private struct BlockInfo
    {
        public int BlockWidth;
        public int BlockHeight;
        public int Width;
        public int Height;
        public bool DualPlane;
        public int PlaneSelector;
        public int WeightRange;
        public int WeightCount;
        public int PartitionCount;
        public int CemRange;
        public int EndpointValueCount;
        public int[] Cem;
        public int ConfigBits;
        public int WeightBits;
    }

    private static bool TryReadParams(ReadOnlySpan<byte> block, int blockWidth, int blockHeight, out BlockInfo info)
    {
        info = new BlockInfo { BlockWidth = blockWidth, BlockHeight = blockHeight, Cem = new int[4] };
        int b0 = block[0], b1 = block[1];
        int mode = b0 | (b1 << 8);
        info.DualPlane = (b1 & 4) != 0;
        info.WeightRange = ((b0 >> 4) & 1) | ((b1 << 2) & 8);
        if ((b0 & 3) != 0)
        {
            info.WeightRange |= (b0 << 1) & 6;
            switch (b0 & 0xC)
            {
                case 0:
                    info.Width = ((mode >> 7) & 3) + 4;
                    info.Height = ((b0 >> 5) & 3) + 2;
                    break;
                case 4:
                    info.Width = ((mode >> 7) & 3) + 8;
                    info.Height = ((b0 >> 5) & 3) + 2;
                    break;
                case 8:
                    info.Width = ((b0 >> 5) & 3) + 2;
                    info.Height = ((mode >> 7) & 3) + 8;
                    break;
                default:
                    if ((b1 & 1) != 0)
                    {
                        info.Width = ((b0 >> 7) & 1) + 2;
                        info.Height = ((b0 >> 5) & 3) + 2;
                    }
                    else
                    {
                        info.Width = ((b0 >> 5) & 3) + 2;
                        info.Height = ((b0 >> 7) & 1) + 6;
                    }
                    break;
            }
        }
        else
        {
            info.WeightRange |= (b0 >> 1) & 6;
            switch (mode & 0x180)
            {
                case 0:
                    info.Width = 12;
                    info.Height = ((b0 >> 5) & 3) + 2;
                    break;
                case 0x80:
                    info.Width = ((b0 >> 5) & 3) + 2;
                    info.Height = 12;
                    break;
                case 0x100:
                    info.Width = ((b0 >> 5) & 3) + 6;
                    info.Height = ((b1 >> 1) & 3) + 6;
                    info.DualPlane = false;
                    info.WeightRange &= 7;
                    break;
                default:
                    info.Width = (b0 & 0x20) != 0 ? 10 : 6;
                    info.Height = (b0 & 0x20) != 0 ? 6 : 10;
                    break;
            }
        }
        if (info.Width < 2 || info.Height < 2 || info.Width > blockWidth || info.Height > blockHeight) return false;

        info.PartitionCount = ((b1 >> 3) & 3) + 1;
        info.WeightCount = info.Width * info.Height * (info.DualPlane ? 2 : 1);
        if (info.WeightCount > MaxWeights) return false;

        int weightBits = WeightRangeLevels[info.WeightRange] * info.WeightCount;
        if (WeightRangeTrits[info.WeightRange] == 3) weightBits += (info.WeightCount * 8 + 4) / 5;
        else if (WeightRangeTrits[info.WeightRange] == 5) weightBits += (info.WeightCount * 7 + 2) / 3;
        info.WeightBits = weightBits;

        int cemBase = 0;
        int configBits;
        if (info.PartitionCount == 1)
        {
            info.Cem[0] = (int)(BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(1)) >> 5) & 0xF;
            configBits = 17;
        }
        else
        {
            cemBase = (int)(BinaryPrimitives.ReadUInt16LittleEndian(block.Slice(2)) >> 7) & 3;
            if (cemBase == 0)
            {
                int cem = (block[3] >> 1) & 0xF;
                for (int i = 0; i < info.PartitionCount; i++) info.Cem[i] = cem;
                configBits = 29;
            }
            else
            {
                for (int i = 0; i < info.PartitionCount; i++)
                    info.Cem[i] = (((block[3] >> (i + 1)) & 1) + cemBase - 1) << 2;
                switch (info.PartitionCount)
                {
                    case 2:
                        info.Cem[0] |= (block[3] >> 3) & 3;
                        info.Cem[1] |= (int)Field(block, MaxBlockBits - 2 - weightBits, 2);
                        break;
                    case 3:
                        info.Cem[0] |= (block[3] >> 4) & 1;
                        info.Cem[0] |= (int)Field(block, 122 - weightBits, 2) & 2;
                        info.Cem[1] |= (int)Field(block, 124 - weightBits, 2);
                        info.Cem[2] |= (int)Field(block, 126 - weightBits, 2);
                        break;
                    default:
                        for (int i = 0; i < 4; i++) info.Cem[i] |= (int)Field(block, 120 + i * 2 - weightBits, 2);
                        break;
                }
                configBits = 25 + info.PartitionCount * 3;
            }
        }
        if (info.DualPlane)
        {
            configBits += 2;
            int planePosition = cemBase != 0 ? 130 - weightBits - info.PartitionCount * 3 : 126 - weightBits;
            if (planePosition < 0 || planePosition > MaxBlockBits - 2) return false;
            info.PlaneSelector = (int)Field(block, planePosition, 2);
        }
        info.ConfigBits = configBits;
        if (configBits + weightBits > MaxBlockBits) return false;

        int remainBits = MaxBlockBits - configBits - weightBits;
        info.EndpointValueCount = 0;
        for (int i = 0; i < info.PartitionCount; i++) info.EndpointValueCount += ((info.Cem[i] >> 1) & 6) + 2;
        if (info.EndpointValueCount > 32) return false;

        bool found = false;
        for (int i = 0; i < EndpointRangeTrits.Length && !found; i++)
        {
            int bits = RangeBits(EndpointRangeTrits[i], EndpointRangeLevels[i], info.EndpointValueCount);
            if (bits <= remainBits)
            {
                info.CemRange = i;
                found = true;
            }
        }
        return found;
    }

    private const int MaxBlockBits = 128;

    private static int RangeBits(int trits, int levels, int count) => trits switch
    {
        3 => count * levels + (count * 8 + 4) / 5,
        5 => count * levels + (count * 7 + 2) / 3,
        _ => count * levels,
    };

    private static ulong Field(ReadOnlySpan<byte> block, int position, int length)
    {
        if (length <= 0) return 0;
        var value = BinaryPrimitives.ReadUInt128LittleEndian(block);
        return (ulong)((value >> position) & ((UInt128.One << length) - 1));
    }

    private static ulong ReverseBits(ulong value, int length)
    {
        ulong result = 0;
        for (int i = 0; i < length; i++) result |= ((value >> i) & 1) << (length - 1 - i);
        return result;
    }

    private static ulong Chunk(ReadOnlySpan<byte> block, int start, int length, bool reverse)
    {
        ulong value = Field(block, start, length);
        return reverse ? ReverseBits(value, length) : value;
    }

    private static void DecodeIntSeq(ReadOnlySpan<byte> block, int offset, int trits, int levels, int count, bool reverse, Span<int> bits, Span<int> nonBits)
    {
        int mask = (1 << levels) - 1;
        int n = 0;
        if (trits == 3)
        {
            int groups = (count + 4) / 5;
            int lastCount = (count + 4) % 5 + 1;
            int groupSize = 8 + 5 * levels;
            int lastSize = (groupSize * lastCount + 4) / 5;
            for (int i = 0; i < groups; i++)
            {
                int size = i < groups - 1 ? groupSize : lastSize;
                int start = reverse ? offset - i * groupSize - size : offset + i * groupSize;
                ulong d = Chunk(block, start, size, reverse);
                int x = (int)((d >> levels & 3) | (d >> (levels * 2) & 0xC) | (d >> (levels * 3) & 0x10) | (d >> (levels * 4) & 0x60) | (d >> (levels * 5) & 0x80));
                for (int j = 0; j < 5 && n < count; j++, n++)
                {
                    bits[n] = (int)(d >> (TritShift[j] + levels * j) & (ulong)mask);
                    nonBits[n] = AstcTables.Trits[j][x];
                }
            }
        }
        else if (trits == 5)
        {
            int groups = (count + 2) / 3;
            int lastCount = (count + 2) % 3 + 1;
            int groupSize = 7 + 3 * levels;
            int lastSize = (groupSize * lastCount + 2) / 3;
            for (int i = 0; i < groups; i++)
            {
                int size = i < groups - 1 ? groupSize : lastSize;
                int start = reverse ? offset - i * groupSize - size : offset + i * groupSize;
                ulong d = Chunk(block, start, size, reverse);
                int x = (int)((d >> levels & 7) | (d >> (levels * 2) & 0x18) | (d >> (levels * 3) & 0x60));
                for (int j = 0; j < 3 && n < count; j++, n++)
                {
                    bits[n] = (int)(d >> (QuintShift[j] + levels * j) & (ulong)mask);
                    nonBits[n] = AstcTables.Quints[j][x];
                }
            }
        }
        else
        {
            for (; n < count; n++)
            {
                int start = reverse ? offset - (n + 1) * levels : offset + n * levels;
                bits[n] = (int)Chunk(block, start, levels, reverse);
                nonBits[n] = 0;
            }
        }
    }

    private static bool TryDecodeEndpoints(ReadOnlySpan<byte> block, ref BlockInfo info, Span<int> endpoints)
    {
        for (int i = 0; i < info.PartitionCount; i++)
            if (HdrEndpointModes[info.Cem[i]]) return false;

        int trits = EndpointRangeTrits[info.CemRange];
        int levels = EndpointRangeLevels[info.CemRange];
        int count = info.EndpointValueCount;
        Span<int> bits = stackalloc int[32];
        Span<int> nonBits = stackalloc int[32];
        DecodeIntSeq(block, info.PartitionCount == 1 ? 17 : 29, trits, levels, count, false, bits, nonBits);

        Span<int> values = stackalloc int[32];
        UnquantiseEndpoints(trits, levels, count, bits, nonBits, values);

        int pointer = 0;
        for (int part = 0; part < info.PartitionCount; part++)
        {
            int cem = info.Cem[part];
            WriteEndpoint(cem, values.Slice(pointer), endpoints.Slice(part * 8, 8));
            pointer += ((cem >> 1) & 6) + 2;
        }
        return true;
    }

    private static void UnquantiseEndpoints(int trits, int levels, int count, ReadOnlySpan<int> bits, ReadOnlySpan<int> nonBits, Span<int> values)
    {
        for (int i = 0; i < count; i++)
        {
            if (trits == 3)
            {
                int a = (bits[i] & 1) * 0x1FF;
                int x = bits[i] >> 1;
                int b = levels switch
                {
                    1 => 0,
                    2 => 0b100010110 * x,
                    3 => x << 7 | x << 2 | x,
                    4 => x << 6 | x,
                    5 => x << 5 | x >> 2,
                    _ => x << 4 | x >> 4,
                };
                values[i] = (a & 0x80) | (((nonBits[i] * TritMultiplier[levels] + b) ^ a) >> 2);
            }
            else if (trits == 5)
            {
                int a = (bits[i] & 1) * 0x1FF;
                int x = bits[i] >> 1;
                int b = levels switch
                {
                    1 => 0,
                    2 => 0b100001100 * x,
                    3 => x << 7 | x << 1 | x >> 1,
                    4 => x << 6 | x >> 1,
                    _ => x << 5 | x >> 3,
                };
                values[i] = (a & 0x80) | (((nonBits[i] * QuintMultiplier[levels] + b) ^ a) >> 2);
            }
            else
            {
                int v = bits[i];
                values[i] = levels switch
                {
                    1 => v * 0xFF,
                    2 => v * 0x55,
                    3 => v << 5 | v << 2 | v >> 1,
                    4 => v << 4 | v,
                    5 => v << 3 | v >> 2,
                    6 => v << 2 | v >> 4,
                    7 => v << 1 | v >> 6,
                    _ => v,
                };
            }
        }
    }

    private static void TransferSigned(Span<int> values, int low, int high)
    {
        values[low] = (values[low] >> 1) | (values[high] & 0x80);
        values[high] = (values[high] >> 1) & 0x3F;
        if ((values[high] & 0x20) != 0) values[high] -= 0x40;
    }

    private static int Clamp(int value) => Math.Clamp(value, 0, 255);

    private static void WriteEndpoint(int cem, Span<int> v, Span<int> e)
    {
        switch (cem)
        {
            case 0:
                Set(e, v[0], v[0], v[0], 255, v[1], v[1], v[1], 255);
                break;
            case 1:
                {
                    int l0 = (v[0] >> 2) | (v[1] & 0xC0);
                    int l1 = Clamp(l0 + (v[1] & 0x3F));
                    Set(e, l0, l0, l0, 255, l1, l1, l1, 255);
                    break;
                }
            case 4:
                Set(e, v[0], v[0], v[0], v[2], v[1], v[1], v[1], v[3]);
                break;
            case 5:
                TransferSigned(v, 0, 1);
                TransferSigned(v, 2, 3);
                v[1] += v[0];
                Set(e, Clamp(v[0]), Clamp(v[0]), Clamp(v[0]), Clamp(v[2]), Clamp(v[1]), Clamp(v[1]), Clamp(v[1]), Clamp(v[2] + v[3]));
                break;
            case 6:
                Set(e, v[0] * v[3] >> 8, v[1] * v[3] >> 8, v[2] * v[3] >> 8, 255, v[0], v[1], v[2], 255);
                break;
            case 8:
                if (v[0] + v[2] + v[4] <= v[1] + v[3] + v[5]) Set(e, v[0], v[2], v[4], 255, v[1], v[3], v[5], 255);
                else Blue(e, v[1], v[3], v[5], 255, v[0], v[2], v[4], 255, clamp: false);
                break;
            case 9:
                TransferSigned(v, 0, 1);
                TransferSigned(v, 2, 3);
                TransferSigned(v, 4, 5);
                if (v[1] + v[3] + v[5] >= 0)
                    Set(e, Clamp(v[0]), Clamp(v[2]), Clamp(v[4]), 255, Clamp(v[0] + v[1]), Clamp(v[2] + v[3]), Clamp(v[4] + v[5]), 255);
                else
                    Blue(e, v[0] + v[1], v[2] + v[3], v[4] + v[5], 255, v[0], v[2], v[4], 255, clamp: true);
                break;
            case 10:
                Set(e, v[0] * v[3] >> 8, v[1] * v[3] >> 8, v[2] * v[3] >> 8, v[4], v[0], v[1], v[2], v[5]);
                break;
            case 12:
                if (v[0] + v[2] + v[4] <= v[1] + v[3] + v[5]) Set(e, v[0], v[2], v[4], v[6], v[1], v[3], v[5], v[7]);
                else Blue(e, v[1], v[3], v[5], v[7], v[0], v[2], v[4], v[6], clamp: false);
                break;
            case 13:
                TransferSigned(v, 0, 1);
                TransferSigned(v, 2, 3);
                TransferSigned(v, 4, 5);
                TransferSigned(v, 6, 7);
                if (v[1] + v[3] + v[5] >= 0)
                    Set(e, Clamp(v[0]), Clamp(v[2]), Clamp(v[4]), Clamp(v[6]), Clamp(v[0] + v[1]), Clamp(v[2] + v[3]), Clamp(v[4] + v[5]), Clamp(v[6] + v[7]));
                else
                    Blue(e, v[0] + v[1], v[2] + v[3], v[4] + v[5], v[6] + v[7], v[0], v[2], v[4], v[6], clamp: true);
                break;
            default:
                Set(e, 255, 0, 255, 255, 255, 0, 255, 255);
                break;
        }
    }

    private static void Set(Span<int> e, int r1, int g1, int b1, int a1, int r2, int g2, int b2, int a2)
    {
        e[0] = r1;
        e[1] = g1;
        e[2] = b1;
        e[3] = a1;
        e[4] = r2;
        e[5] = g2;
        e[6] = b2;
        e[7] = a2;
    }

    private static void Blue(Span<int> e, int r1, int g1, int b1, int a1, int r2, int g2, int b2, int a2, bool clamp)
    {
        e[0] = Fix((r1 + b1) >> 1, clamp);
        e[1] = Fix((g1 + b1) >> 1, clamp);
        e[2] = Fix(b1, clamp);
        e[3] = Fix(a1, clamp);
        e[4] = Fix((r2 + b2) >> 1, clamp);
        e[5] = Fix((g2 + b2) >> 1, clamp);
        e[6] = Fix(b2, clamp);
        e[7] = Fix(a2, clamp);
    }

    private static int Fix(int value, bool clamp) => clamp ? Clamp(value) : value;

    private static bool TryDecodeWeights(ReadOnlySpan<byte> block, ref BlockInfo info, Span<int> weights)
    {
        int range = info.WeightRange;
        int trits = WeightRangeTrits[range];
        int levels = WeightRangeLevels[range];
        if (trits == 0 && levels == 0) return false;
        int count = info.WeightCount;
        Span<int> bits = stackalloc int[MaxWeights];
        Span<int> nonBits = stackalloc int[MaxWeights];
        DecodeIntSeq(block, MaxBlockBits, trits, levels, count, true, bits, nonBits);
        Span<int> values = stackalloc int[WeightBufferLength];
        UnquantiseWeights(trits, levels, count, bits, nonBits, values);
        InterpolateWeights(ref info, values, weights);
        return true;
    }

    private static void UnquantiseWeights(int trits, int levels, int count, ReadOnlySpan<int> bits, ReadOnlySpan<int> nonBits, Span<int> values)
    {
        if (trits == 0)
        {
            for (int i = 0; i < count; i++)
            {
                int v = bits[i];
                values[i] = levels switch
                {
                    1 => v != 0 ? 63 : 0,
                    2 => v << 4 | v << 2 | v,
                    3 => v << 3 | v,
                    4 => v << 2 | v >> 2,
                    _ => v << 1 | v >> 4,
                };
                if (levels >= 1 && values[i] > 32) values[i]++;
            }
            return;
        }
        if (levels == 0)
        {
            int scale = trits == 3 ? 32 : 16;
            for (int i = 0; i < count; i++) values[i] = nonBits[i] * scale;
            return;
        }
        for (int i = 0; i < count; i++)
        {
            int v;
            if (trits == 3)
            {
                v = levels switch
                {
                    1 => nonBits[i] * 50,
                    2 => nonBits[i] * 23 + ((bits[i] & 2) != 0 ? 0b1000101 : 0),
                    _ => nonBits[i] * 11 + ((bits[i] << 4 | bits[i] >> 1) & 0b1100011),
                };
            }
            else
            {
                v = levels switch
                {
                    1 => nonBits[i] * 28,
                    _ => nonBits[i] * 13 + ((bits[i] & 2) != 0 ? 0b1000010 : 0),
                };
            }
            int a = (bits[i] & 1) * 0x7F;
            v = (a & 0x20) | ((v ^ a) >> 2);
            if (v > 32) v++;
            values[i] = v;
        }
    }

    private static void InterpolateWeights(ref BlockInfo info, ReadOnlySpan<int> values, Span<int> weights)
    {
        int bw = info.BlockWidth;
        int bh = info.BlockHeight;
        int ds = (1024 + bw / 2) / (bw - 1);
        int dt = (1024 + bh / 2) / (bh - 1);
        int planes = info.DualPlane ? 2 : 1;
        for (int t = 0, i = 0; t < bh; t++)
        {
            for (int s = 0; s < bw; s++, i++)
            {
                int gs = (ds * s * (info.Width - 1) + 32) >> 6;
                int gt = (dt * t * (info.Height - 1) + 32) >> 6;
                int fs = gs & 0xF;
                int ft = gt & 0xF;
                int v = (gs >> 4) + (gt >> 4) * info.Width;
                int w11 = (fs * ft + 8) >> 4;
                int w10 = ft - w11;
                int w01 = fs - w11;
                int w00 = 16 - fs - ft + w11;
                for (int p = 0; p < planes; p++)
                {
                    int p00 = values[v * planes + p];
                    int p01 = values[(v + 1) * planes + p];
                    int p10 = values[(v + info.Width) * planes + p];
                    int p11 = values[(v + info.Width + 1) * planes + p];
                    weights[i * 2 + p] = (p00 * w00 + p01 * w01 + p10 * w10 + p11 * w11 + 8) >> 4;
                }
            }
        }
    }

    private static void SelectPartition(ReadOnlySpan<byte> block, ref BlockInfo info, Span<int> partition)
    {
        int bw = info.BlockWidth;
        int bh = info.BlockHeight;
        bool small = bw * bh < 31;
        uint seed = (uint)(BinaryPrimitives.ReadUInt32LittleEndian(block) >> 13 & 0x3FF) | (uint)(info.PartitionCount - 1) << 10;
        uint rnum = seed;
        rnum ^= rnum >> 15;
        rnum -= rnum << 17;
        rnum += rnum << 7;
        rnum += rnum << 4;
        rnum ^= rnum >> 5;
        rnum += rnum << 16;
        rnum ^= rnum >> 7;
        rnum ^= rnum >> 3;
        rnum ^= rnum << 6;
        rnum ^= rnum >> 17;
        Span<int> seeds = stackalloc int[8];
        for (int i = 0; i < 8; i++)
        {
            int s = (int)(rnum >> (i * 4) & 0xF);
            seeds[i] = s * s;
        }
        int[] shifts = [(seed & 2) != 0 ? 4 : 5, info.PartitionCount == 3 ? 6 : 5];
        for (int i = 0; i < 8; i++)
        {
            int shift = (seed & 1) != 0 ? shifts[i % 2] : shifts[1 - i % 2];
            seeds[i] >>= shift;
        }
        for (int t = 0, i = 0; t < bh; t++)
        {
            for (int s = 0; s < bw; s++, i++)
            {
                int x = small ? s << 1 : s;
                int y = small ? t << 1 : t;
                int a = (seeds[0] * x + seeds[1] * y + (int)(rnum >> 14)) & 0x3F;
                int b = (seeds[2] * x + seeds[3] * y + (int)(rnum >> 10)) & 0x3F;
                int c = info.PartitionCount < 3 ? 0 : (seeds[4] * x + seeds[5] * y + (int)(rnum >> 6)) & 0x3F;
                int d = info.PartitionCount < 4 ? 0 : (seeds[6] * x + seeds[7] * y + (int)(rnum >> 2)) & 0x3F;
                partition[i] = a >= b && a >= c && a >= d ? 0 : b >= c && b >= d ? 1 : c >= d ? 2 : 3;
            }
        }
    }

    private static void ApplyColours(ref BlockInfo info, ReadOnlySpan<int> endpoints, ReadOnlySpan<int> weights, ReadOnlySpan<int> partition, Span<uint> tile)
    {
        int count = info.BlockWidth * info.BlockHeight;
        Span<int> plane = stackalloc int[4];
        plane[info.PlaneSelector] = 1;
        for (int i = 0; i < count; i++)
        {
            int part = info.PartitionCount > 1 ? partition[i] : 0;
            var e = endpoints.Slice(part * 8, 8);
            int r = SelectColour(e[0], e[4], weights[i * 2 + (info.DualPlane ? plane[0] : 0)]);
            int g = SelectColour(e[1], e[5], weights[i * 2 + (info.DualPlane ? plane[1] : 0)]);
            int b = SelectColour(e[2], e[6], weights[i * 2 + (info.DualPlane ? plane[2] : 0)]);
            int a = SelectColour(e[3], e[7], weights[i * 2 + (info.DualPlane ? plane[3] : 0)]);
            tile[i] = Pack(r, g, b, a);
        }
    }

    private static int SelectColour(int v0, int v1, int weight) =>
        ((((v0 << 8 | v0) * (64 - weight) + (v1 << 8 | v1) * weight + 32) >> 6) * 255 + 32768) / 65536;
}
