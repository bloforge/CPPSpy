using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal sealed class CrunchUnpacker
{
    internal const int Dxt1 = 0;
    internal const int Dxt5 = 2;
    internal const int Etc1 = 10;
    internal const int Etc2A = 12;

    private const int MaxSymbols = 8192;
    private const int SmallZeroRun = 17;
    private const int LargeZeroRun = 18;
    private const int SmallRepeat = 19;
    private const int LargeRepeat = 20;

    private static readonly int[] MostProbableCodeLengthCodes =
    [
        SmallZeroRun, LargeZeroRun, SmallRepeat, LargeRepeat,
        0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15, 16,
    ];

    private static readonly int[] Dxt5FromLinearBase = [0, 2, 3, 4, 5, 6, 7, 1];

    private readonly byte[] _data;
    private readonly int _format;
    private readonly CrunchPalette _colorEndpointsPalette;
    private readonly CrunchPalette _colorSelectorsPalette;
    private readonly CrunchPalette _alphaEndpointsPalette;
    private readonly CrunchPalette _alphaSelectorsPalette;
    private CrunchModel _reference = null!;
    private readonly CrunchModel[] _endpointDelta = new CrunchModel[2];
    private readonly CrunchModel[] _selectorDelta = new CrunchModel[2];
    private uint[] _colorEndpoints = [];
    private uint[] _colorSelectors = [];
    private ushort[] _alphaEndpoints = [];
    private ushort[] _alphaSelectors = [];

    private CrunchUnpacker(byte[] data, int format, CrunchHeader header)
    {
        _data = data;
        _format = format;
        _colorEndpointsPalette = header.ColorEndpoints;
        _colorSelectorsPalette = header.ColorSelectors;
        _alphaEndpointsPalette = header.AlphaEndpoints;
        _alphaSelectorsPalette = header.AlphaSelectors;
    }

    public static byte[] UnpackLevelZero(byte[] data, int format, CrunchHeader header)
    {
        var unpacker = new CrunchUnpacker(data, format, header);
        unpacker.ReadTables(header);
        unpacker.DecodePalettes();
        return unpacker.Unpack(header);
    }

    private bool HasEtcColor => _format is Etc1 or Etc2A;

    private bool HasSubblocks => _format is Etc1 or Etc2A;

    private void ReadTables(CrunchHeader header)
    {
        var reader = new CrunchBitReader(_data, header.TablesOffset, header.TablesSize);
        _reference = ReadModel(reader);
        if (_colorEndpointsPalette.Count == 0 && _alphaEndpointsPalette.Count == 0)
            throw new InvalidDataException("crunch file has no palettes");
        if (_colorEndpointsPalette.Count > 0)
        {
            _endpointDelta[0] = ReadModel(reader);
            _selectorDelta[0] = ReadModel(reader);
        }
        if (_alphaEndpointsPalette.Count > 0)
        {
            _endpointDelta[1] = ReadModel(reader);
            _selectorDelta[1] = ReadModel(reader);
        }
    }

    private void DecodePalettes()
    {
        if (_colorEndpointsPalette.Count > 0)
        {
            DecodeColorEndpoints();
            DecodeColorSelectors();
        }
        if (_alphaEndpointsPalette.Count > 0)
        {
            DecodeAlphaEndpoints();
            if (_format == Etc2A) DecodeEtcAlphaSelectors();
            else DecodeDxtAlphaSelectors();
        }
    }

    private void DecodeColorEndpoints()
    {
        var reader = new CrunchBitReader(_data, _colorEndpointsPalette.Offset, _colorEndpointsPalette.Size);
        var models = new CrunchModel[HasEtcColor ? 1 : 2];
        for (int i = 0; i < models.Length; i++) models[i] = ReadModel(reader);
        _colorEndpoints = new uint[_colorEndpointsPalette.Count];
        uint a = 0, b = 0, c = 0, d = 0, e = 0, f = 0;
        for (int i = 0; i < _colorEndpoints.Length; i++)
        {
            if (HasEtcColor)
            {
                for (b = 0; b < 32; b += 8) a += Symbol(reader, models[0]) << (int)b;
                a &= 0x1F1F1F1F;
                _colorEndpoints[i] = HasSubblocks ? a : (a & 0x07000000) << 5 | (a & 0x07000000) << 2 | 0x02000000 | (a & 0x001F1F1F) << 3;
            }
            else
            {
                a = (a + Symbol(reader, models[0])) & 31;
                b = (b + Symbol(reader, models[1])) & 63;
                c = (c + Symbol(reader, models[0])) & 31;
                d = (d + Symbol(reader, models[0])) & 31;
                e = (e + Symbol(reader, models[1])) & 63;
                f = (f + Symbol(reader, models[0])) & 31;
                _colorEndpoints[i] = c | b << 5 | a << 11 | f << 16 | e << 21 | d << 27;
            }
        }
    }

    private void DecodeColorSelectors()
    {
        var reader = new CrunchBitReader(_data, _colorSelectorsPalette.Offset, _colorSelectorsPalette.Size);
        var model = ReadModel(reader);
        int count = _colorSelectorsPalette.Count;
        _colorSelectors = new uint[count << (HasSubblocks ? 1 : 0)];
        uint s = 0;
        for (int i = 0; i < count; i++)
        {
            for (int j = 0; j < 32; j += 4) s ^= Symbol(reader, model) << j;
            if (HasEtcColor)
            {
                uint selector = (~s & 0xAAAAAAAA) | (~(s ^ s >> 1) & 0x55555555);
                uint t = 8;
                for (uint h = 0; h < 4; h++, t -= 15)
                {
                    for (uint w = 0; w < 4; w++, t += 4)
                    {
                        if (HasSubblocks)
                        {
                            uint s0 = selector >> (int)(w << 3 | h << 1);
                            _colorSelectors[i << 1] |= ((s0 >> 1 & 1) | (s0 & 1) << 16) << (int)(t & 15);
                        }
                        uint s1 = selector >> (int)(h << 3 | w << 1);
                        _colorSelectors[HasSubblocks ? i << 1 | 1 : i] |= ((s1 >> 1 & 1) | (s1 & 1) << 16) << (int)(t & 15);
                    }
                }
            }
            else
            {
                _colorSelectors[i] = ((s ^ s << 1) & 0xAAAAAAAA) | (s >> 1 & 0x55555555);
            }
        }
    }

    private void DecodeAlphaEndpoints()
    {
        var reader = new CrunchBitReader(_data, _alphaEndpointsPalette.Offset, _alphaEndpointsPalette.Size);
        var model = ReadModel(reader);
        _alphaEndpoints = new ushort[_alphaEndpointsPalette.Count];
        uint a = 0, b = 0;
        for (int i = 0; i < _alphaEndpoints.Length; i++)
        {
            a = (a + Symbol(reader, model)) & 255;
            b = (b + Symbol(reader, model)) & 255;
            _alphaEndpoints[i] = (ushort)(a | b << 8);
        }
    }

    private void DecodeDxtAlphaSelectors()
    {
        var reader = new CrunchBitReader(_data, _alphaSelectorsPalette.Offset, _alphaSelectorsPalette.Size);
        var model = ReadModel(reader);
        _alphaSelectors = new ushort[_alphaSelectorsPalette.Count * 3];
        var fromLinear = new uint[64];
        for (int i = 0; i < 64; i++) fromLinear[i] = (uint)(Dxt5FromLinearBase[i & 7] | Dxt5FromLinearBase[i >> 3] << 3);
        uint s0Linear = 0, s1Linear = 0;
        for (int i = 0; i < _alphaSelectors.Length;)
        {
            uint s0 = 0, s1 = 0;
            for (int j = 0; j < 24; j += 6)
            {
                s0Linear ^= Symbol(reader, model) << j;
                s0 |= fromLinear[s0Linear >> j & 0x3F] << j;
            }
            for (int j = 0; j < 24; j += 6)
            {
                s1Linear ^= Symbol(reader, model) << j;
                s1 |= fromLinear[s1Linear >> j & 0x3F] << j;
            }
            _alphaSelectors[i++] = (ushort)s0;
            _alphaSelectors[i++] = (ushort)(s0 >> 16 | s1 << 8);
            _alphaSelectors[i++] = (ushort)(s1 >> 8);
        }
    }

    private void DecodeEtcAlphaSelectors()
    {
        var reader = new CrunchBitReader(_data, _alphaSelectorsPalette.Offset, _alphaSelectorsPalette.Size);
        var model = ReadModel(reader);
        int groups = _alphaSelectorsPalette.Count;
        var bytes = new byte[groups * 12 + 16];
        var sLinear = new byte[8];
        for (int group = 0; group < groups; group++)
        {
            int data = group * 12;
            byte sGroup = 0;
            for (int p = 0; p < 16; p++)
            {
                if ((p & 1) != 0)
                {
                    sGroup = (byte)(sGroup >> 3);
                }
                else
                {
                    sLinear[p >> 1] ^= (byte)Symbol(reader, model);
                    sGroup = sLinear[p >> 1];
                }
                int s = sGroup & 7;
                if (s <= 3) s = 3 - s;
                int d = 3 * (p + 1);
                int byteOffset = d >> 3;
                int bitOffset = d & 7;
                bytes[data + byteOffset] |= (byte)(s << (8 - bitOffset));
                if (bitOffset < 3) bytes[data + byteOffset - 1] |= (byte)(s >> bitOffset);
                d = (d + 9 * ((p & 3) - (p >> 2))) & 0xFF;
                byteOffset = d >> 3;
                bitOffset = d & 7;
                bytes[data + byteOffset + 6] |= (byte)(s << (8 - bitOffset));
                if (bitOffset < 3) bytes[data + byteOffset + 5] |= (byte)(s >> bitOffset);
            }
        }
        _alphaSelectors = new ushort[groups * 6];
        for (int i = 0; i < _alphaSelectors.Length; i++) _alphaSelectors[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2, 2));
    }

    private byte[] Unpack(CrunchHeader header)
    {
        int blocksX = (header.Width + 3) >> 2;
        int blocksY = (header.Height + 3) >> 2;
        int blockBytes = _format is Dxt1 or Etc1 ? 8 : 16;
        var output = new byte[blocksX * blocksY * blockBytes];
        if (_colorEndpointsPalette.Count == 0 || _colorSelectorsPalette.Count == 0)
            throw new InvalidDataException("crunch file has no color palette");
        if (_format is Dxt5 or Etc2A && (_alphaEndpointsPalette.Count == 0 || _alphaSelectorsPalette.Count == 0))
            throw new InvalidDataException("crunch file has no alpha palette");
        var reader = new CrunchBitReader(_data, header.LevelOffsets[0], header.LevelEnd(0) - header.LevelOffsets[0]);
        switch (_format)
        {
            case Dxt1: UnpackDxt1(reader, output, blocksX, blocksY); break;
            case Dxt5: UnpackDxt5(reader, output, blocksX, blocksY); break;
            case Etc1: UnpackEtc1(reader, output, blocksX, blocksY); break;
            case Etc2A: UnpackEtc2A(reader, output, blocksX, blocksY); break;
            default: throw new InvalidDataException("crunch format is not supported");
        }
        return output;
    }

    private struct BlockBuffer
    {
        public byte EndpointReference;
        public ushort ColorIndex;
        public ushort Alpha0Index;
    }

    private void UnpackDxt1(CrunchBitReader reader, byte[] output, int outWidth, int outHeight)
    {
        int width = outWidth + 1 & ~1;
        int height = outHeight + 1 & ~1;
        var buffer = new BlockBuffer[width];
        uint colorIndex = 0;
        byte referenceGroup = 0;
        for (int y = 0; y < height; y++)
        {
            bool visibleY = y < outHeight;
            for (int x = 0; x < width; x++)
            {
                bool visible = visibleY && x < outWidth;
                if ((y & 1) == 0 && (x & 1) == 0) referenceGroup = (byte)Symbol(reader, _reference);
                byte endpointReference;
                if ((y & 1) != 0)
                {
                    endpointReference = buffer[x].EndpointReference;
                }
                else
                {
                    endpointReference = (byte)(referenceGroup & 3);
                    referenceGroup >>= 2;
                    buffer[x].EndpointReference = (byte)(referenceGroup & 3);
                    referenceGroup >>= 2;
                }
                colorIndex = NextColorIndex(reader, endpointReference, colorIndex, ref buffer[x]);
                uint selector = Symbol(reader, _selectorDelta[0]);
                if (visible)
                {
                    int at = (y * outWidth + x) * 8;
                    WriteUInt32(output, at, ColorEndpoint(colorIndex));
                    WriteUInt32(output, at + 4, ColorSelector(selector));
                }
            }
        }
    }

    private uint NextColorIndex(CrunchBitReader reader, byte endpointReference, uint colorIndex, ref BlockBuffer buffer)
    {
        if (endpointReference == 0)
        {
            colorIndex = WrapColor(colorIndex + Symbol(reader, _endpointDelta[0]));
            buffer.ColorIndex = (ushort)colorIndex;
            return colorIndex;
        }
        if (endpointReference == 1)
        {
            buffer.ColorIndex = (ushort)colorIndex;
            return colorIndex;
        }
        return buffer.ColorIndex;
    }

    private void UnpackDxt5(CrunchBitReader reader, byte[] output, int outWidth, int outHeight)
    {
        int width = outWidth + 1 & ~1;
        int height = outHeight + 1 & ~1;
        var buffer = new BlockBuffer[width];
        uint colorIndex = 0, alphaIndex = 0;
        byte referenceGroup = 0;
        for (int y = 0; y < height; y++)
        {
            bool visibleY = y < outHeight;
            for (int x = 0; x < width; x++)
            {
                bool visible = visibleY && x < outWidth;
                if ((y & 1) == 0 && (x & 1) == 0) referenceGroup = (byte)Symbol(reader, _reference);
                byte endpointReference;
                if ((y & 1) != 0)
                {
                    endpointReference = buffer[x].EndpointReference;
                }
                else
                {
                    endpointReference = (byte)(referenceGroup & 3);
                    referenceGroup >>= 2;
                    buffer[x].EndpointReference = (byte)(referenceGroup & 3);
                    referenceGroup >>= 2;
                }
                if (endpointReference == 0)
                {
                    colorIndex = WrapColor(colorIndex + Symbol(reader, _endpointDelta[0]));
                    alphaIndex = WrapAlpha(alphaIndex + Symbol(reader, _endpointDelta[1]));
                    buffer[x].ColorIndex = (ushort)colorIndex;
                    buffer[x].Alpha0Index = (ushort)alphaIndex;
                }
                else if (endpointReference == 1)
                {
                    buffer[x].ColorIndex = (ushort)colorIndex;
                    buffer[x].Alpha0Index = (ushort)alphaIndex;
                }
                else
                {
                    colorIndex = buffer[x].ColorIndex;
                    alphaIndex = buffer[x].Alpha0Index;
                }
                uint colorSelector = Symbol(reader, _selectorDelta[0]);
                uint alphaSelector = Symbol(reader, _selectorDelta[1]);
                if (visible)
                {
                    int at = (y * outWidth + x) * 16;
                    WriteAlphaBlock(output, at, alphaIndex, alphaSelector * 3);
                    WriteUInt32(output, at + 8, ColorEndpoint(colorIndex));
                    WriteUInt32(output, at + 12, ColorSelector(colorSelector));
                }
            }
        }
    }

    private void WriteAlphaBlock(byte[] output, int at, uint alphaIndex, uint selectorBase)
    {
        if (selectorBase + 3 > _alphaSelectors.Length) throw new InvalidDataException("crunch alpha selector is out of range");
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at, 2), AlphaEndpoint(alphaIndex));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at + 2, 2), _alphaSelectors[selectorBase]);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at + 4, 2), _alphaSelectors[selectorBase + 1]);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at + 6, 2), _alphaSelectors[selectorBase + 2]);
    }

    private void UnpackEtc1(CrunchBitReader reader, byte[] output, int outWidth, int outHeight)
    {
        int width = outWidth + 1 & ~1;
        int height = outHeight + 1 & ~1;
        var buffer = new BlockBuffer[width << 1];
        uint colorIndex = 0, diagonalIndex = 0;
        byte referenceGroup = 0;
        for (int y = 0; y < height; y++)
        {
            bool visibleY = y < outHeight;
            for (int x = 0; x < width; x++)
            {
                bool visible = visibleY && x < outWidth;
                byte endpointReference;
                if ((y & 1) != 0)
                {
                    endpointReference = buffer[x << 1].EndpointReference;
                }
                else
                {
                    referenceGroup = (byte)Symbol(reader, _reference);
                    endpointReference = (byte)((referenceGroup & 3) | (referenceGroup >> 2 & 12));
                    buffer[x << 1].EndpointReference = (byte)((referenceGroup >> 2 & 3) | (referenceGroup >> 4 & 12));
                }
                if ((endpointReference & 3) == 0)
                {
                    colorIndex = WrapColor(colorIndex + Symbol(reader, _endpointDelta[0]));
                    buffer[x << 1].ColorIndex = (ushort)colorIndex;
                }
                else if ((endpointReference & 3) == 1)
                {
                    buffer[x << 1].ColorIndex = (ushort)colorIndex;
                }
                else if ((endpointReference & 3) == 3)
                {
                    colorIndex = diagonalIndex;
                    buffer[x << 1].ColorIndex = (ushort)colorIndex;
                }
                else
                {
                    colorIndex = buffer[x << 1].ColorIndex;
                }
                endpointReference >>= 2;
                var e0 = Bytes(ColorEndpoint(colorIndex));
                uint selectorIndex = Symbol(reader, _selectorDelta[0]);
                if (endpointReference != 0) colorIndex = WrapColor(colorIndex + Symbol(reader, _endpointDelta[0]));
                diagonalIndex = buffer[x << 1 | 1].ColorIndex;
                buffer[x << 1 | 1].ColorIndex = (ushort)colorIndex;
                var e1 = Bytes(ColorEndpoint(colorIndex));
                if (visible)
                {
                    int flip = (endpointReference >> 1) ^ 1;
                    WriteEtcBlock(output, (y * outWidth + x) * 8, e0, e1, flip, selectorIndex);
                }
            }
        }
    }

    private void UnpackEtc2A(CrunchBitReader reader, byte[] output, int outWidth, int outHeight)
    {
        int width = outWidth + 1 & ~1;
        int height = outHeight + 1 & ~1;
        var buffer = new BlockBuffer[width << 1];
        uint colorIndex = 0, diagonalColorIndex = 0, alphaIndex = 0, diagonalAlphaIndex = 0;
        byte referenceGroup = 0;
        for (int y = 0; y < height; y++)
        {
            bool visibleY = y < outHeight;
            for (int x = 0; x < width; x++)
            {
                bool visible = visibleY && x < outWidth;
                byte endpointReference;
                if ((y & 1) != 0)
                {
                    endpointReference = buffer[x << 1].EndpointReference;
                }
                else
                {
                    referenceGroup = (byte)Symbol(reader, _reference);
                    endpointReference = (byte)((referenceGroup & 3) | (referenceGroup >> 2 & 12));
                    buffer[x << 1].EndpointReference = (byte)((referenceGroup >> 2 & 3) | (referenceGroup >> 4 & 12));
                }
                if ((endpointReference & 3) == 0)
                {
                    colorIndex = WrapColor(colorIndex + Symbol(reader, _endpointDelta[0]));
                    alphaIndex = WrapAlpha(alphaIndex + Symbol(reader, _endpointDelta[1]));
                    buffer[x << 1].ColorIndex = (ushort)colorIndex;
                    buffer[x << 1].Alpha0Index = (ushort)alphaIndex;
                }
                else if ((endpointReference & 3) == 1)
                {
                    buffer[x << 1].ColorIndex = (ushort)colorIndex;
                    buffer[x << 1].Alpha0Index = (ushort)alphaIndex;
                }
                else if ((endpointReference & 3) == 3)
                {
                    colorIndex = diagonalColorIndex;
                    alphaIndex = diagonalAlphaIndex;
                    buffer[x << 1].ColorIndex = (ushort)colorIndex;
                    buffer[x << 1].Alpha0Index = (ushort)alphaIndex;
                }
                else
                {
                    colorIndex = buffer[x << 1].ColorIndex;
                    alphaIndex = buffer[x << 1].Alpha0Index;
                }
                endpointReference >>= 2;
                var e0 = Bytes(ColorEndpoint(colorIndex));
                uint colorSelector = Symbol(reader, _selectorDelta[0]);
                uint alphaSelector = Symbol(reader, _selectorDelta[1]);
                if (endpointReference != 0) colorIndex = WrapColor(colorIndex + Symbol(reader, _endpointDelta[0]));
                var e1 = Bytes(ColorEndpoint(colorIndex));
                diagonalColorIndex = buffer[x << 1 | 1].ColorIndex;
                diagonalAlphaIndex = buffer[x << 1 | 1].Alpha0Index;
                buffer[x << 1 | 1].ColorIndex = (ushort)colorIndex;
                buffer[x << 1 | 1].Alpha0Index = (ushort)alphaIndex;
                if (visible)
                {
                    int flip = (endpointReference >> 1) ^ 1;
                    int at = (y * outWidth + x) * 16;
                    WriteAlphaBlock(output, at, alphaIndex, alphaSelector * 6 + (uint)(flip != 0 ? 3 : 0));
                    WriteEtcBlock(output, at + 8, e0, e1, flip, colorSelector);
                }
            }
        }
    }

    private void WriteEtcBlock(byte[] output, int at, byte[] e0, byte[] e1, int flip, uint selectorIndex)
    {
        int diff = 1;
        for (int c = 0; diff != 0 && c < 3; c++)
            diff = e0[c] + 3 >= e1[c] && e1[c] + 4 >= e0[c] ? diff : 0;
        Span<byte> block = stackalloc byte[4];
        for (int c = 0; c < 3; c++)
        {
            block[c] = diff != 0
                ? (byte)(e0[c] << 3 | (e1[c] - e0[c]) & 7)
                : (byte)((e0[c] << 3 & 0xF0) | e1[c] >> 1);
        }
        block[3] = (byte)(e0[3] << 5 | e1[3] << 2 | diff << 1 | flip);
        block.CopyTo(output.AsSpan(at, 4));
        WriteUInt32(output, at + 4, ColorSelector(selectorIndex << 1 | (uint)flip));
    }

    private uint WrapColor(uint index)
    {
        uint count = (uint)_colorEndpoints.Length;
        return index >= count ? index - count : index;
    }

    private uint WrapAlpha(uint index)
    {
        uint count = (uint)_alphaEndpoints.Length;
        return index >= count ? index - count : index;
    }

    private uint ColorEndpoint(uint index)
    {
        if (index >= _colorEndpoints.Length) throw new InvalidDataException("crunch color endpoint is out of range");
        return _colorEndpoints[index];
    }

    private uint ColorSelector(uint index)
    {
        if (index >= _colorSelectors.Length) throw new InvalidDataException("crunch color selector is out of range");
        return _colorSelectors[index];
    }

    private ushort AlphaEndpoint(uint index)
    {
        if (index >= _alphaEndpoints.Length) throw new InvalidDataException("crunch alpha endpoint is out of range");
        return _alphaEndpoints[index];
    }

    private static byte[] Bytes(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static void WriteUInt32(byte[] output, int at, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(at, 4), value);

    private static uint Symbol(CrunchBitReader reader, CrunchModel model)
    {
        int symbol = model.Decode(reader);
        if (symbol < 0) throw new InvalidDataException("crunch stream is not valid");
        return (uint)symbol;
    }

    private static CrunchModel ReadModel(CrunchBitReader reader)
    {
        uint total = reader.Bits(14);
        if (total > MaxSymbols) throw new InvalidDataException("crunch table is too large");
        if (total == 0) return CrunchModel.FromCodeSizes([]) ?? throw new InvalidDataException("crunch table is not valid");
        var sizes = new int[total];
        int count = (int)reader.Bits(5);
        if (count is < 1 or > 21) throw new InvalidDataException("crunch table is not valid");
        var lengthSizes = new int[21];
        for (int i = 0; i < count; i++) lengthSizes[MostProbableCodeLengthCodes[i]] = (int)reader.Bits(3);
        var lengths = CrunchModel.FromCodeSizes(lengthSizes) ?? throw new InvalidDataException("crunch table is not valid");
        int offset = 0;
        while (offset < total)
        {
            int remaining = (int)total - offset;
            uint code = Symbol(reader, lengths);
            if (code <= 16)
            {
                sizes[offset++] = (int)code;
            }
            else if (code == SmallZeroRun)
            {
                int run = (int)reader.Bits(3) + 3;
                if (run > remaining) throw new InvalidDataException("crunch table is not valid");
                offset += run;
            }
            else if (code == LargeZeroRun)
            {
                int run = (int)reader.Bits(7) + 11;
                if (run > remaining) throw new InvalidDataException("crunch table is not valid");
                offset += run;
            }
            else if (code is SmallRepeat or LargeRepeat)
            {
                int run = code == SmallRepeat ? (int)reader.Bits(2) + 3 : (int)reader.Bits(6) + 7;
                if (offset == 0 || run > remaining || sizes[offset - 1] == 0) throw new InvalidDataException("crunch table is not valid");
                int previous = sizes[offset - 1];
                for (int k = 0; k < run; k++) sizes[offset++] = previous;
            }
            else
            {
                throw new InvalidDataException("crunch table is not valid");
            }
        }
        return CrunchModel.FromCodeSizes(sizes) ?? throw new InvalidDataException("crunch table is not valid");
    }
}
