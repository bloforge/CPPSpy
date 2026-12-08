using System.Buffers.Binary;
using System.Numerics;

namespace CppSpy.Core.Assets;

internal sealed record VorbisSetupModes(int ModeBits, IReadOnlyList<bool> LongBlocks)
{
    private const byte SetupType = 0x05;
    private const int SyncPattern = 0x564342;
    private static readonly byte[] Signature = "vorbis"u8.ToArray();

    public static Result<VorbisSetupModes> Parse(byte[] setup, int channels)
    {
        if (setup.Length < 7 || setup[0] != SetupType || !setup.AsSpan(1, 6).SequenceEqual(Signature))
            return Result<VorbisSetupModes>.Fail("vorbis setup header is not valid");
        try
        {
            var reader = new BitReader(setup, 7 * 8);
            int codebooks = (int)reader.Read(8) + 1;
            for (int i = 0; i < codebooks; i++) SkipCodebook(reader);
            int times = (int)reader.Read(6) + 1;
            for (int i = 0; i < times; i++)
            {
                if (reader.Read(16) != 0) return Result<VorbisSetupModes>.Fail("vorbis time transform is not valid");
            }
            int floors = (int)reader.Read(6) + 1;
            for (int i = 0; i < floors; i++)
            {
                var error = SkipFloor(reader);
                if (error is not null) return Result<VorbisSetupModes>.Fail(error);
            }
            int residues = (int)reader.Read(6) + 1;
            for (int i = 0; i < residues; i++)
            {
                var error = SkipResidue(reader);
                if (error is not null) return Result<VorbisSetupModes>.Fail(error);
            }
            int mappings = (int)reader.Read(6) + 1;
            for (int i = 0; i < mappings; i++)
            {
                var error = SkipMapping(reader, channels);
                if (error is not null) return Result<VorbisSetupModes>.Fail(error);
            }
            int modeCount = (int)reader.Read(6) + 1;
            var longBlocks = new bool[modeCount];
            for (int i = 0; i < modeCount; i++)
            {
                longBlocks[i] = reader.Read(1) != 0;
                reader.Read(16);
                reader.Read(16);
                reader.Read(8);
            }
            if (reader.Read(1) != 1) return Result<VorbisSetupModes>.Fail("vorbis setup framing bit is missing");
            if (!reader.AtEnd(setup.Length)) return Result<VorbisSetupModes>.Fail("vorbis setup header has extra data");
            return Result<VorbisSetupModes>.Ok(new VorbisSetupModes(Ilog(modeCount - 1), longBlocks));
        }
        catch (AssetFormatException exception)
        {
            return Result<VorbisSetupModes>.Fail(exception.Message);
        }
    }

    private static int Ilog(long value) => value <= 0 ? 0 : 64 - BitOperations.LeadingZeroCount((ulong)value);

    private static void SkipCodebook(BitReader reader)
    {
        if (reader.Read(24) != SyncPattern) throw new AssetFormatException("vorbis codebook sync is missing");
        long dimensions = reader.Read(16);
        long entries = reader.Read(24);
        if (reader.Read(1) != 0)
        {
            reader.Read(5);
            long current = 0;
            while (current < entries)
            {
                current += reader.Read(Ilog(entries - current));
                if (current > entries) throw new AssetFormatException("vorbis codebook lengths are not valid");
            }
        }
        else
        {
            bool sparse = reader.Read(1) != 0;
            for (long i = 0; i < entries; i++)
            {
                if (sparse && reader.Read(1) == 0) continue;
                reader.Read(5);
            }
        }
        int lookup = (int)reader.Read(4);
        if (lookup is 0) return;
        if (lookup is not (1 or 2)) throw new AssetFormatException("vorbis codebook lookup type is not valid");
        reader.Read(32);
        reader.Read(32);
        int valueBits = (int)reader.Read(4) + 1;
        reader.Read(1);
        long values = lookup == 1 ? Lookup1Values(entries, (int)dimensions) : entries * dimensions;
        reader.Skip(values * valueBits);
    }

    private static string? SkipFloor(BitReader reader)
    {
        int type = (int)reader.Read(16);
        if (type == 0)
        {
            reader.Read(8);
            reader.Read(16);
            reader.Read(16);
            reader.Read(6);
            reader.Read(8);
            int books = (int)reader.Read(4) + 1;
            reader.Skip(8L * books);
            return null;
        }
        if (type != 1) return $"vorbis floor type {type} is not supported";
        int partitions = (int)reader.Read(5);
        var classes = new int[partitions];
        int maxClass = -1;
        for (int i = 0; i < partitions; i++)
        {
            classes[i] = (int)reader.Read(4);
            maxClass = Math.Max(maxClass, classes[i]);
        }
        var dimensions = new int[maxClass + 1];
        for (int i = 0; i <= maxClass; i++)
        {
            dimensions[i] = (int)reader.Read(3) + 1;
            int subclassBits = (int)reader.Read(2);
            if (subclassBits != 0) reader.Read(8);
            reader.Skip(8L << subclassBits);
        }
        reader.Read(2);
        int rangeBits = (int)reader.Read(4);
        long values = 0;
        foreach (int classNumber in classes) values += dimensions[classNumber];
        reader.Skip(values * rangeBits);
        return null;
    }

    private static string? SkipResidue(BitReader reader)
    {
        int type = (int)reader.Read(16);
        if (type > 2) return $"vorbis residue type {type} is not valid";
        reader.Read(24);
        reader.Read(24);
        reader.Read(24);
        int classifications = (int)reader.Read(6) + 1;
        reader.Read(8);
        var cascade = new int[classifications];
        for (int i = 0; i < classifications; i++)
        {
            int low = (int)reader.Read(3);
            int high = reader.Read(1) != 0 ? (int)reader.Read(5) : 0;
            cascade[i] = (high << 3) | low;
        }
        foreach (int bits in cascade) reader.Skip(8L * BitOperations.PopCount((uint)bits));
        return null;
    }

    private static string? SkipMapping(BitReader reader, int channels)
    {
        if (reader.Read(16) != 0) return "vorbis mapping type is not valid";
        int submaps = reader.Read(1) != 0 ? (int)reader.Read(4) + 1 : 1;
        if (reader.Read(1) != 0)
        {
            int steps = (int)reader.Read(8) + 1;
            int bits = Ilog(channels - 1);
            for (int i = 0; i < steps; i++)
            {
                reader.Read(bits);
                reader.Read(bits);
            }
        }
        reader.Read(2);
        if (submaps > 1) reader.Skip(4L * channels);
        reader.Skip(24L * submaps);
        return null;
    }

    private static long Lookup1Values(long entries, int dimensions)
    {
        long r = (long)Math.Pow(entries, 1.0 / dimensions);
        while (PowerAtMost(r + 1, dimensions, entries)) r++;
        while (r > 0 && !PowerAtMost(r, dimensions, entries)) r--;
        return r;
    }

    private static bool PowerAtMost(long value, int exponent, long limit)
    {
        long product = 1;
        for (int i = 0; i < exponent; i++)
        {
            product *= value;
            if (product > limit) return false;
        }
        return true;
    }

    private sealed class BitReader(byte[] data, long position)
    {
        private long _position = position;

        public long Read(int count)
        {
            long value = 0;
            for (int i = 0; i < count; i++)
            {
                value |= (long)Bit() << i;
            }
            return value;
        }

        public void Skip(long count)
        {
            if (count < 0 || _position + count > (long)data.Length * 8)
                throw new AssetFormatException("vorbis setup header is truncated");
            _position += count;
        }

        public bool AtEnd(int length) => _position > (long)(length - 1) * 8 && _position <= (long)length * 8;

        private int Bit()
        {
            if (_position >= (long)data.Length * 8) throw new AssetFormatException("vorbis setup header is truncated");
            int bit = (data[_position >> 3] >> (int)(_position & 7)) & 1;
            _position++;
            return bit;
        }
    }
}
