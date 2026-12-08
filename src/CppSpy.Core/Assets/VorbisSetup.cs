namespace CppSpy.Core.Assets;

internal sealed class VorbisSetup
{
    public required IReadOnlyList<VorbisCodebook> Codebooks { get; init; }
    public required IReadOnlyList<VorbisFloor1> Floors { get; init; }
    public required IReadOnlyList<VorbisResidue> Residues { get; init; }
    public required IReadOnlyList<VorbisMapping> Mappings { get; init; }
    public required IReadOnlyList<VorbisMode> Modes { get; init; }

    internal static bool HasMagic(byte[] packet) =>
        packet.Length >= 7 && packet[1] == 'v' && packet[2] == 'o' && packet[3] == 'r' && packet[4] == 'b' && packet[5] == 'i' && packet[6] == 's';

    public static Result<VorbisSetup> Parse(byte[] packet, int channels)
    {
        if (packet.Length < 7 || packet[0] != 5 || !HasMagic(packet))
            return Result<VorbisSetup>.Fail("not a vorbis setup header");
        try
        {
            return Result<VorbisSetup>.Ok(Read(new VorbisBitReader(packet[7..]), channels));
        }
        catch (VorbisFormatException exception)
        {
            return Result<VorbisSetup>.Fail(exception.Message);
        }
    }

    private static VorbisSetup Read(VorbisBitReader reader, int channels)
    {
        int codebookCount = reader.ReadInt(8) + 1;
        var codebooks = new VorbisCodebook[codebookCount];
        for (int i = 0; i < codebookCount; i++) codebooks[i] = VorbisCodebook.Read(reader);

        int timeCount = reader.ReadInt(6) + 1;
        for (int i = 0; i < timeCount; i++)
        {
            if (reader.ReadInt(16) != 0) throw new VorbisFormatException("time domain transform is not valid");
        }

        int floorCount = reader.ReadInt(6) + 1;
        var floors = new VorbisFloor1[floorCount];
        for (int i = 0; i < floorCount; i++)
        {
            int type = reader.ReadInt(16);
            if (type == 0) throw new VorbisFormatException("floor 0 is not supported");
            if (type != 1) throw new VorbisFormatException("floor type is not valid");
            floors[i] = VorbisFloor1.Read(reader, codebooks.Length);
        }

        int residueCount = reader.ReadInt(6) + 1;
        var residues = new VorbisResidue[residueCount];
        for (int i = 0; i < residueCount; i++)
        {
            int type = reader.ReadInt(16);
            if (type > 2) throw new VorbisFormatException("residue type is not valid");
            residues[i] = VorbisResidue.Read(reader, type, codebooks.Length);
        }

        int mappingCount = reader.ReadInt(6) + 1;
        var mappings = new VorbisMapping[mappingCount];
        for (int i = 0; i < mappingCount; i++)
        {
            mappings[i] = VorbisMapping.Read(reader, channels, floors.Length, residues.Length);
        }

        int modeCount = reader.ReadInt(6) + 1;
        var modes = new VorbisMode[modeCount];
        for (int i = 0; i < modeCount; i++)
        {
            bool blockFlag = reader.ReadBit();
            if (reader.ReadInt(16) != 0 || reader.ReadInt(16) != 0) throw new VorbisFormatException("mode window or transform type is not valid");
            int mapping = reader.ReadInt(8);
            if (mapping >= mappings.Length) throw new VorbisFormatException("mode refers to a missing mapping");
            modes[i] = new VorbisMode(blockFlag, mapping);
        }

        if (!reader.ReadBit()) throw new VorbisFormatException("setup header framing bit is not set");
        return new VorbisSetup
        {
            Codebooks = codebooks,
            Floors = floors,
            Residues = residues,
            Mappings = mappings,
            Modes = modes,
        };
    }
}

internal sealed record VorbisMode(bool BlockFlag, int Mapping);

internal sealed class VorbisFloor1
{
    public required int[] PartitionClasses { get; init; }
    public required int[] ClassDimensions { get; init; }
    public required int[] ClassSubclasses { get; init; }
    public required int[] ClassMasterbooks { get; init; }
    public required int[][] SubclassBooks { get; init; }
    public required int Multiplier { get; init; }
    public required int[] XList { get; init; }
    public required int[] LowNeighbors { get; init; }
    public required int[] HighNeighbors { get; init; }
    public required int[] SortedByX { get; init; }

    public static VorbisFloor1 Read(VorbisBitReader reader, int codebookCount)
    {
        int partitions = reader.ReadInt(5);
        var partitionClasses = new int[partitions];
        int maxClass = -1;
        for (int i = 0; i < partitions; i++)
        {
            partitionClasses[i] = reader.ReadInt(4);
            maxClass = Math.Max(maxClass, partitionClasses[i]);
        }

        int classCount = maxClass + 1;
        var classDimensions = new int[classCount];
        var classSubclasses = new int[classCount];
        var classMasterbooks = new int[classCount];
        var subclassBooks = new int[classCount][];
        for (int c = 0; c < classCount; c++)
        {
            classDimensions[c] = reader.ReadInt(3) + 1;
            classSubclasses[c] = reader.ReadInt(2);
            classMasterbooks[c] = -1;
            if (classSubclasses[c] != 0)
            {
                classMasterbooks[c] = reader.ReadInt(8);
                if (classMasterbooks[c] >= codebookCount) throw new VorbisFormatException("floor masterbook is not valid");
            }
            subclassBooks[c] = new int[1 << classSubclasses[c]];
            for (int j = 0; j < subclassBooks[c].Length; j++)
            {
                int book = reader.ReadInt(8) - 1;
                if (book >= codebookCount) throw new VorbisFormatException("floor subclass book is not valid");
                subclassBooks[c][j] = book;
            }
        }

        int multiplier = reader.ReadInt(2) + 1;
        int rangeBits = reader.ReadInt(4);
        var xList = new List<int> { 0, 1 << rangeBits };
        for (int i = 0; i < partitions; i++)
        {
            int dims = classDimensions[partitionClasses[i]];
            for (int j = 0; j < dims; j++) xList.Add(reader.ReadInt(rangeBits));
        }

        var xs = xList.ToArray();
        if (xs.Distinct().Count() != xs.Length) throw new VorbisFormatException("floor x positions are not unique");

        var low = new int[xs.Length];
        var high = new int[xs.Length];
        for (int i = 2; i < xs.Length; i++)
        {
            low[i] = 0;
            high[i] = 1;
            for (int j = 0; j < i; j++)
            {
                if (xs[j] < xs[i] && xs[j] > xs[low[i]]) low[i] = j;
                if (xs[j] > xs[i] && xs[j] < xs[high[i]]) high[i] = j;
            }
        }

        return new VorbisFloor1
        {
            PartitionClasses = partitionClasses,
            ClassDimensions = classDimensions,
            ClassSubclasses = classSubclasses,
            ClassMasterbooks = classMasterbooks,
            SubclassBooks = subclassBooks,
            Multiplier = multiplier,
            XList = xs,
            LowNeighbors = low,
            HighNeighbors = high,
            SortedByX = Enumerable.Range(0, xs.Length).OrderBy(i => xs[i]).ToArray(),
        };
    }
}

internal sealed class VorbisResidue
{
    public required int Type { get; init; }
    public required int Begin { get; init; }
    public required int End { get; init; }
    public required int PartitionSize { get; init; }
    public required int Classifications { get; init; }
    public required int ClassBook { get; init; }
    public required int[][] Books { get; init; }

    public static VorbisResidue Read(VorbisBitReader reader, int type, int codebookCount)
    {
        int begin = reader.ReadInt(24);
        int end = reader.ReadInt(24);
        int partitionSize = reader.ReadInt(24) + 1;
        int classifications = reader.ReadInt(6) + 1;
        int classBook = reader.ReadInt(8);
        if (classBook >= codebookCount) throw new VorbisFormatException("residue classbook is not valid");

        var cascades = new int[classifications];
        for (int c = 0; c < classifications; c++)
        {
            int low = reader.ReadInt(3);
            int high = reader.ReadBit() ? reader.ReadInt(5) : 0;
            cascades[c] = high << 3 | low;
        }

        var books = new int[classifications][];
        for (int c = 0; c < classifications; c++)
        {
            books[c] = new int[8];
            for (int pass = 0; pass < 8; pass++)
            {
                books[c][pass] = -1;
                if ((cascades[c] & 1 << pass) == 0) continue;
                int book = reader.ReadInt(8);
                if (book >= codebookCount) throw new VorbisFormatException("residue book is not valid");
                books[c][pass] = book;
            }
        }

        return new VorbisResidue
        {
            Type = type,
            Begin = begin,
            End = end,
            PartitionSize = partitionSize,
            Classifications = classifications,
            ClassBook = classBook,
            Books = books,
        };
    }
}

internal sealed class VorbisMapping
{
    public required int[] SubmapFloor { get; init; }
    public required int[] SubmapResidue { get; init; }
    public required int[] Magnitudes { get; init; }
    public required int[] Angles { get; init; }
    public required int[] Mux { get; init; }

    public static VorbisMapping Read(VorbisBitReader reader, int channels, int floorCount, int residueCount)
    {
        if (reader.ReadInt(16) != 0) throw new VorbisFormatException("mapping type is not valid");
        int submaps = reader.ReadBit() ? reader.ReadInt(4) + 1 : 1;

        int steps = 0;
        int[] magnitudes = [];
        int[] angles = [];
        if (reader.ReadBit())
        {
            steps = reader.ReadInt(8) + 1;
            magnitudes = new int[steps];
            angles = new int[steps];
            int bits = VorbisBitReader.Ilog((uint)(channels - 1));
            for (int i = 0; i < steps; i++)
            {
                magnitudes[i] = reader.ReadInt(bits);
                angles[i] = reader.ReadInt(bits);
                if (magnitudes[i] >= channels || angles[i] >= channels || magnitudes[i] == angles[i])
                    throw new VorbisFormatException("channel coupling step is not valid");
            }
        }

        if (reader.ReadInt(2) != 0) throw new VorbisFormatException("mapping reserved field is not zero");

        var mux = new int[channels];
        if (submaps > 1)
        {
            for (int c = 0; c < channels; c++)
            {
                mux[c] = reader.ReadInt(4);
                if (mux[c] >= submaps) throw new VorbisFormatException("channel mux is not valid");
            }
        }

        var floor = new int[submaps];
        var residue = new int[submaps];
        for (int s = 0; s < submaps; s++)
        {
            reader.ReadInt(8);
            floor[s] = reader.ReadInt(8);
            residue[s] = reader.ReadInt(8);
            if (floor[s] >= floorCount) throw new VorbisFormatException("mapping floor is not valid");
            if (residue[s] >= residueCount) throw new VorbisFormatException("mapping residue is not valid");
        }

        return new VorbisMapping
        {
            SubmapFloor = floor,
            SubmapResidue = residue,
            Magnitudes = magnitudes,
            Angles = angles,
            Mux = mux,
        };
    }
}
