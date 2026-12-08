namespace CppSpy.Core.Assets;

internal sealed class VorbisCodebook
{
    private const uint SyncPattern = 0x564342;
    private const int MaxCodeLength = 32;
    private const int Unused = -1;
    private const int LeafBase = -2;
    private const int FastBits = 10;

    private readonly int[] _tree;
    private readonly int[] _fast;

    private VorbisCodebook(int dimensions, int entries, int[] tree, int[] fast, float[]? vectors)
    {
        Dimensions = dimensions;
        Entries = entries;
        _tree = tree;
        _fast = fast;
        Vectors = vectors;
    }

    public int Dimensions { get; }

    public int Entries { get; }

    public float[]? Vectors { get; }

    public static VorbisCodebook Read(VorbisBitReader reader)
    {
        if (reader.Read(24) != SyncPattern) throw new VorbisFormatException("codebook sync pattern is missing");
        int dimensions = reader.ReadInt(16);
        int entries = reader.ReadInt(24);
        if (dimensions < 1) throw new VorbisFormatException("codebook has no dimensions");
        if (entries < 1) throw new VorbisFormatException("codebook has no entries");
        int[] lengths = ReadLengths(reader, entries);
        long[] codes = AssignCodes(lengths);
        int[] tree = BuildTree(lengths, codes);
        int[] fast = BuildFastTable(lengths, codes);
        float[]? vectors = ReadVectors(reader, dimensions, entries);
        return new VorbisCodebook(dimensions, entries, tree, fast, vectors);
    }

    public int DecodeEntry(VorbisBitReader reader)
    {
        int packed = _fast[reader.Peek(FastBits)];
        int length = packed & 31;
        if (length != 0)
        {
            reader.Consume(length);
            return packed >> 5;
        }
        return DecodeSlow(reader);
    }

    public void DecodeVector(VorbisBitReader reader, float[] destination, int offset)
    {
        if (Vectors is null) throw new VorbisFormatException("codebook has no vector values");
        int entry = DecodeEntry(reader);
        Array.Copy(Vectors, entry * Dimensions, destination, offset, Dimensions);
    }

    private int DecodeSlow(VorbisBitReader reader)
    {
        int node = 0;
        while (true)
        {
            int next = _tree[node * 2 + (reader.ReadBit() ? 1 : 0)];
            if (next == Unused) throw new VorbisFormatException("invalid huffman codeword");
            if (next <= LeafBase) return LeafBase - next;
            node = next;
        }
    }

    private static int[] ReadLengths(VorbisBitReader reader, int entries)
    {
        var lengths = new int[entries];
        if (reader.ReadBit())
        {
            int current = 0;
            int length = reader.ReadInt(5) + 1;
            while (current < entries)
            {
                int run = reader.ReadInt(VorbisBitReader.Ilog((uint)(entries - current)));
                if (run > entries - current) throw new VorbisFormatException("codebook length run is out of range");
                for (int i = 0; i < run; i++) lengths[current + i] = length;
                current += run;
                length++;
                if (length > MaxCodeLength + 1) throw new VorbisFormatException("codebook code length is too long");
            }
            return lengths;
        }

        bool sparse = reader.ReadBit();
        for (int i = 0; i < entries; i++)
        {
            if (sparse && !reader.ReadBit()) continue;
            lengths[i] = reader.ReadInt(5) + 1;
        }
        return lengths;
    }

    private static int[] BuildTree(int[] lengths, long[] codes)
    {
        int maxLength = lengths.Max();
        int usedEntries = lengths.Count(length => length > 0);
        var tree = new int[2 * (usedEntries * maxLength + 1)];
        Array.Fill(tree, Unused);
        int nodes = 1;

        for (int entry = 0; entry < lengths.Length; entry++)
        {
            int length = lengths[entry];
            if (length == 0) continue;
            long value = codes[entry];
            int node = 0;
            for (int bit = length - 1; bit >= 0; bit--)
            {
                int side = (int)((value >> bit) & 1);
                int slot = node * 2 + side;
                if (bit == 0)
                {
                    if (tree[slot] != Unused) throw new VorbisFormatException("codebook prefix collision");
                    tree[slot] = LeafBase - entry;
                    break;
                }
                if (tree[slot] == Unused)
                {
                    tree[slot] = nodes;
                    nodes++;
                }
                else if (tree[slot] <= LeafBase)
                {
                    throw new VorbisFormatException("codebook prefix collision");
                }
                node = tree[slot];
            }
        }
        return tree;
    }

    private static int[] BuildFastTable(int[] lengths, long[] codes)
    {
        var fast = new int[1 << FastBits];
        for (int entry = 0; entry < lengths.Length; entry++)
        {
            int length = lengths[entry];
            if (length == 0 || length > FastBits) continue;
            int reversed = 0;
            for (int bit = 0; bit < length; bit++) reversed |= (int)((codes[entry] >> bit) & 1) << (length - 1 - bit);
            int packed = entry << 5 | length;
            for (int high = 0; high < 1 << (FastBits - length); high++)
            {
                fast[reversed | high << length] = packed;
            }
        }
        return fast;
    }

    private static long[] AssignCodes(int[] lengths)
    {
        var codes = new long[lengths.Length];
        var available = new uint[MaxCodeLength + 1];
        int first = Array.FindIndex(lengths, length => length > 0);
        if (first < 0) throw new VorbisFormatException("codebook has no used entries");
        for (int i = 1; i <= lengths[first]; i++) available[i] = 1u << (32 - i);
        for (int entry = first + 1; entry < lengths.Length; entry++)
        {
            int length = lengths[entry];
            if (length == 0) continue;
            int z = length;
            while (z > 0 && available[z] == 0) z--;
            if (z == 0) throw new VorbisFormatException("codebook is over-subscribed");
            uint node = available[z];
            available[z] = 0;
            codes[entry] = node >> (32 - length);
            for (int y = z + 1; y <= length; y++) available[y] = node + (1u << (32 - y));
        }
        return codes;
    }

    private static float[]? ReadVectors(VorbisBitReader reader, int dimensions, int entries)
    {
        int lookupType = reader.ReadInt(4);
        if (lookupType == 0) return null;
        if (lookupType > 2) throw new VorbisFormatException("codebook lookup type is not valid");

        float minimum = reader.ReadFloat32();
        float delta = reader.ReadFloat32();
        int valueBits = reader.ReadInt(4) + 1;
        bool sequence = reader.ReadBit();
        int lookupValues = lookupType == 1 ? Lookup1Values(entries, dimensions) : entries * dimensions;
        var multiplicands = new float[lookupValues];
        for (int i = 0; i < lookupValues; i++) multiplicands[i] = reader.ReadInt(valueBits);

        var vectors = new float[entries * dimensions];
        for (int entry = 0; entry < entries; entry++)
        {
            float last = 0;
            int divisor = 1;
            for (int j = 0; j < dimensions; j++)
            {
                int index = lookupType == 1
                    ? entry / divisor % lookupValues
                    : entry * dimensions + j;
                float value = multiplicands[index] * delta + minimum + last;
                vectors[entry * dimensions + j] = value;
                if (sequence) last = value;
                if (lookupType == 1) divisor *= lookupValues;
            }
        }
        return vectors;
    }

    private static int Lookup1Values(int entries, int dimensions)
    {
        int result = 1;
        while (Power(result + 1, dimensions) <= entries) result++;
        return result;
    }

    private static long Power(long value, int exponent)
    {
        long result = 1;
        for (int i = 0; i < exponent && result <= int.MaxValue; i++) result *= value;
        return result;
    }
}
