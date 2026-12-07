using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class LzmaDecoder
{
    private const int HeaderSize = 5;
    private const int PropertyCount = 9 * 5 * 5;
    private const int StateCount = 12;
    private const int MaxPosStates = 16;
    private const int MatchMinLength = 2;
    private const int EndPosModelIndex = 14;
    private const int FullDistances = 128;
    private const int AlignBits = 4;
    private const int LiteralCoderSize = 0x300;
    private const int LiteralStates = 7;

    public static byte[] Decompress(ReadOnlySpan<byte> input, int decompressedSize)
    {
        if (decompressedSize < 0) throw new AssetFormatException("negative lzma output size");
        if (input.Length < HeaderSize) throw new AssetFormatException("lzma header is cut off");
        int properties = input[0];
        if (properties >= PropertyCount) throw new AssetFormatException("lzma properties are out of range");
        int lc = properties % 9;
        int lp = properties / 9 % 5;
        int pb = properties / 45;
        uint dictionarySize = BinaryPrimitives.ReadUInt32LittleEndian(input[1..]);

        var output = new byte[decompressedSize];
        if (decompressedSize == 0) return output;
        var rc = new RangeDecoder(input.ToArray(), HeaderSize);
        var model = new Model(lc, lp, pb);
        int state = 0, pos = 0;
        uint rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;

        while (pos < decompressedSize)
        {
            int posState = pos & ((1 << pb) - 1);

            if (rc.Bit(model.IsMatch, (state << 4) + posState) == 0)
            {
                output[pos] = DecodeLiteral(rc, model, output, pos, state, rep0);
                pos++;
                state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                continue;
            }

            int length;
            if (rc.Bit(model.IsRep, state) == 0)
            {
                length = model.Length.Decode(rc, posState);
                state = state < LiteralStates ? 7 : 10;
                uint distance = DecodeDistance(rc, model, length);
                if (distance == uint.MaxValue) throw new AssetFormatException("lzma stream ends before the declared size");
                rep3 = rep2;
                rep2 = rep1;
                rep1 = rep0;
                rep0 = distance;
            }
            else
            {
                if (pos == 0) throw new AssetFormatException("lzma match before the first byte");
                if (rc.Bit(model.IsRepG0, state) == 0)
                {
                    if (rc.Bit(model.IsRep0Long, (state << 4) + posState) == 0)
                    {
                        CheckDistance(rep0, pos, dictionarySize);
                        output[pos] = output[pos - (int)rep0 - 1];
                        pos++;
                        state = state < LiteralStates ? 9 : 11;
                        continue;
                    }
                }
                else
                {
                    uint distance;
                    if (rc.Bit(model.IsRepG1, state) == 0)
                    {
                        distance = rep1;
                    }
                    else
                    {
                        if (rc.Bit(model.IsRepG2, state) == 0)
                        {
                            distance = rep2;
                        }
                        else
                        {
                            distance = rep3;
                            rep3 = rep2;
                        }
                        rep2 = rep1;
                    }
                    rep1 = rep0;
                    rep0 = distance;
                }
                length = model.RepLength.Decode(rc, posState);
                state = state < LiteralStates ? 8 : 11;
            }

            int matchLength = length + MatchMinLength;
            CheckDistance(rep0, pos, dictionarySize);
            if (matchLength > decompressedSize - pos) throw new AssetFormatException("lzma match runs past the declared size");
            for (int i = 0; i < matchLength; i++, pos++) output[pos] = output[pos - (int)rep0 - 1];
        }
        return output;
    }

    private static byte DecodeLiteral(RangeDecoder rc, Model model, byte[] output, int pos, int state, uint rep0)
    {
        int previous = pos > 0 ? output[pos - 1] : 0;
        int literalState = ((pos & ((1 << model.Lp) - 1)) << model.Lc) + (previous >> (8 - model.Lc));
        int baseIndex = LiteralCoderSize * literalState;
        int symbol = 1;
        if (state < LiteralStates)
        {
            do
            {
                symbol = (symbol << 1) | rc.Bit(model.Literal, baseIndex + symbol);
            } while (symbol < 0x100);
            return (byte)symbol;
        }

        int matchByte = output[pos - (int)rep0 - 1];
        int offset = 0x100;
        do
        {
            matchByte <<= 1;
            int matchBit = matchByte & offset;
            int bit = rc.Bit(model.Literal, baseIndex + offset + matchBit + symbol);
            symbol = (symbol << 1) | bit;
            offset = bit == 0 ? offset & ~matchBit : offset & matchBit;
        } while (symbol < 0x100);
        return (byte)symbol;
    }

    private static uint DecodeDistance(RangeDecoder rc, Model model, int length)
    {
        int lengthState = Math.Min(length, 3);
        int slot = rc.Tree(model.PosSlot, lengthState << 6, 6);
        if (slot < 4) return (uint)slot;

        int directBits = (slot >> 1) - 1;
        uint distance = (uint)(2 | (slot & 1)) << directBits;
        if (slot < EndPosModelIndex) return distance + (uint)rc.ReverseTree(model.PosSpecial, (int)distance - slot, directBits);

        distance += rc.DirectBits(directBits - AlignBits) << AlignBits;
        return distance + (uint)rc.ReverseTree(model.Align, 0, AlignBits);
    }

    private static void CheckDistance(uint distance, int pos, uint dictionarySize)
    {
        if (distance >= (uint)pos) throw new AssetFormatException("lzma match points before the output");
        if (dictionarySize != 0 && distance >= dictionarySize) throw new AssetFormatException("lzma match is farther than the dictionary");
    }

    private static ushort[] Probs(int count)
    {
        var probs = new ushort[count];
        Array.Fill(probs, (ushort)1024);
        return probs;
    }

    private sealed class Model
    {
        public Model(int lc, int lp, int pb)
        {
            Lc = lc;
            Lp = lp;
            IsMatch = Probs(StateCount * MaxPosStates);
            IsRep = Probs(StateCount);
            IsRepG0 = Probs(StateCount);
            IsRepG1 = Probs(StateCount);
            IsRepG2 = Probs(StateCount);
            IsRep0Long = Probs(StateCount * MaxPosStates);
            PosSlot = Probs(4 << 6);
            PosSpecial = Probs(1 + FullDistances - EndPosModelIndex);
            Align = Probs(1 << AlignBits);
            Literal = Probs(LiteralCoderSize << (lc + lp));
            Length = new LengthDecoder();
            RepLength = new LengthDecoder();
        }

        public int Lc { get; }

        public int Lp { get; }

        public ushort[] IsMatch { get; }

        public ushort[] IsRep { get; }

        public ushort[] IsRepG0 { get; }

        public ushort[] IsRepG1 { get; }

        public ushort[] IsRepG2 { get; }

        public ushort[] IsRep0Long { get; }

        public ushort[] PosSlot { get; }

        public ushort[] PosSpecial { get; }

        public ushort[] Align { get; }

        public ushort[] Literal { get; }

        public LengthDecoder Length { get; }

        public LengthDecoder RepLength { get; }
    }

    private sealed class LengthDecoder
    {
        private readonly ushort[] _choice = Probs(2);
        private readonly ushort[] _low = Probs(MaxPosStates << 3);
        private readonly ushort[] _mid = Probs(MaxPosStates << 3);
        private readonly ushort[] _high = Probs(256);

        public int Decode(RangeDecoder rc, int posState)
        {
            if (rc.Bit(_choice, 0) == 0) return rc.Tree(_low, posState << 3, 3);
            if (rc.Bit(_choice, 1) == 0) return 8 + rc.Tree(_mid, posState << 3, 3);
            return 16 + rc.Tree(_high, 0, 8);
        }
    }

    private sealed class RangeDecoder
    {
        private readonly byte[] _data;
        private int _position;
        private uint _range = uint.MaxValue;
        private uint _code;

        public RangeDecoder(byte[] data, int position)
        {
            _data = data;
            _position = position;
            if (NextByte() != 0) throw new AssetFormatException("lzma range coder does not start with zero");
            for (int i = 0; i < 4; i++) _code = (_code << 8) | NextByte();
        }

        public int Bit(ushort[] probs, int index)
        {
            uint bound = (_range >> 11) * probs[index];
            int bit;
            if (_code < bound)
            {
                _range = bound;
                probs[index] = (ushort)(probs[index] + ((2048 - probs[index]) >> 5));
                bit = 0;
            }
            else
            {
                _range -= bound;
                _code -= bound;
                probs[index] = (ushort)(probs[index] - (probs[index] >> 5));
                bit = 1;
            }
            Normalize();
            return bit;
        }

        public int Tree(ushort[] probs, int offset, int bits)
        {
            int m = 1;
            for (int i = 0; i < bits; i++) m = (m << 1) + Bit(probs, offset + m);
            return m - (1 << bits);
        }

        public int ReverseTree(ushort[] probs, int offset, int bits)
        {
            int m = 1, symbol = 0;
            for (int i = 0; i < bits; i++)
            {
                int bit = Bit(probs, offset + m);
                m = (m << 1) + bit;
                symbol |= bit << i;
            }
            return symbol;
        }

        public uint DirectBits(int count)
        {
            uint result = 0;
            for (int i = 0; i < count; i++)
            {
                _range >>= 1;
                _code -= _range;
                uint mask = 0 - (_code >> 31);
                _code += _range & mask;
                Normalize();
                result = (result << 1) + (mask + 1);
            }
            return result;
        }

        private void Normalize()
        {
            if (_range >= 1 << 24) return;
            _range <<= 8;
            _code = (_code << 8) | NextByte();
        }

        private byte NextByte()
        {
            if (_position >= _data.Length) throw new AssetFormatException("lzma stream is cut off");
            return _data[_position++];
        }
    }
}
