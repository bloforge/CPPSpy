using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static partial class MetadataRecovery
{
    private const uint Sanity = 0xFAB11BAF;

    public static bool LooksStandard(byte[] metadataBytes)
    {
        if (metadataBytes.Length < 264 || BinaryPrimitives.ReadUInt32LittleEndian(metadataBytes) != Sanity) return false;
        int version = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(4));
        if (version is < 24 or > 39) return false;
        int first = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(8));
        int size = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(12));
        return first >= 0 && size >= 0 && (long)first + size <= metadataBytes.Length;
    }

    public readonly record struct AffineXor(int Mul, int Add)
    {
        public byte Key(long position) => (byte)((Mul * position + Add) & 0xFF);
        public bool IsIdentity => Mul == 0 && Add == 0;
        public override string ToString() => IsIdentity ? "none" : $"byte ^ ({Mul} * offset + {Add})";

        public void Apply(byte[] data, int start, int length)
        {
            for (int i = start; i < start + length; i++) data[i] ^= Key(i);
        }
    }

    private static double TextScore(ReadOnlySpan<byte> bytes)
    {
        int good = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            byte current = bytes[i];
            if (current == 0 || current is 9 or 10 or 13 || (current >= 0x20 && current < 0x7F)) { good++; continue; }
            if (current >= 0xC2 && current <= 0xF4)
            {
                int need = current >= 0xF0 ? 3 : current >= 0xE0 ? 2 : 1;
                if (i + need < bytes.Length)
                {
                    bool ok = true;
                    for (int k = 1; k <= need; k++) if ((bytes[i + k] & 0xC0) != 0x80) { ok = false; break; }
                    if (ok) { good += need + 1; i += need; }
                }
            }
        }
        return bytes.Length == 0 ? 0 : (double)good / bytes.Length;
    }

    private static double WordScore(ReadOnlySpan<byte> bytes)
    {
        int good = 0;
        foreach (byte current in bytes)
            if (current == 0 || current == '_' || current is >= (byte)'0' and <= (byte)'9' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'a' and <= (byte)'z') good++;
        return bytes.Length == 0 ? 0 : (double)good / bytes.Length;
    }

    public static AffineXor? DetectCipher(byte[] metadataBytes, int start, int end, out double score)
    {
        score = 0;
        int length = end - start;
        if (length < 256) return null;

        var windows = new List<int>();
        for (int k = 0; k < 8; k++) windows.Add(start + (int)((long)(length - 160) * (2 * k + 1) / 16));

        (double Text, double Word) Score(AffineXor c)
        {
            double text = 0, word = 0;
            var buf = new byte[160];
            foreach (int windowStart in windows)
            {
                for (int i = 0; i < buf.Length; i++) buf[i] = (byte)(metadataBytes[windowStart + i] ^ c.Key(windowStart + i));
                text += TextScore(buf);
                word += WordScore(buf);
            }
            return (text / windows.Count, word / windows.Count);
        }

        var best = new AffineXor(0, 0);
        var bestScore = Score(best);
        if (bestScore.Text < 0.97 || bestScore.Word < 0.6)
        {
            for (int multiplier = 0; multiplier < 256; multiplier++)
                for (int addend = 0; addend < 256; addend++)
                {
                    var cipher = new AffineXor(multiplier, addend);

                    int w0 = windows[0];
                    int ok = 0;
                    for (int i = 0; i < 24; i++)
                    {
                        byte b = (byte)(metadataBytes[w0 + i] ^ cipher.Key(w0 + i));
                        if (b == 0 || (b >= 0x20 && b < 0x7F)) ok++;
                    }
                    if (ok < 20) continue;
                    var s = Score(cipher);
                    if (s.Text > bestScore.Text || (s.Text == bestScore.Text && s.Word > bestScore.Word)) { bestScore = s; best = cipher; }
                }
        }
        score = bestScore.Text;
        return bestScore.Text >= 0.9 ? best : null;
    }

    private sealed record Kind(string Name, int Rec, int TokenOffset, uint Top, int MinRun);

    private static readonly Kind[] Kinds =
    {
        new("typeDefinitions", 88, 84, 0x02, 12),
        new("methods32", 32, 20, 0x06, 24),
        new("methods36", 36, 24, 0x06, 24),
        new("fields", 12, 8, 0x04, 24),
        new("parameters", 12, 4, 0x08, 24),
        new("properties", 20, 16, 0x17, 12),
        new("events", 24, 20, 0x14, 6),
    };

    private sealed record Run(int Offset, int Count, int Rec);

    private sealed record Found(int Offset, int Count, int Rec)
    {
        public int Size => Count * Rec;
        public int End => Offset + Size;
    }

    private static Found? FindTable(uint[] words, Kind kind)
    {
        int step = kind.Rec / 4, tw = kind.TokenOffset / 4;
        var runs = new List<Run>();
        for (int i = 0; i + tw < words.Length;)
        {
            uint token = words[i + tw];
            if ((token >> 24) == kind.Top && (token & 0xFFFFFF) < 0x300000)
            {
                int count = 1, j = i;
                while (true)
                {
                    int nextIndex = j + step;
                    if (nextIndex + tw >= words.Length) break;
                    uint nextToken = words[nextIndex + tw];
                    if ((nextToken >> 24) == kind.Top && (nextToken & 0xFFFFFF) < 0x300000) { count++; j = nextIndex; }
                    else break;
                }
                if (count >= kind.MinRun) { runs.Add(new Run(i * 4, count, kind.Rec)); i = j + step; continue; }
            }
            i++;
        }

        Found? best = null;
        int runIndex = 0;
        while (runIndex < runs.Count)
        {
            var first = runs[runIndex];
            int offset = first.Offset, count = first.Count;
            int k = runIndex + 1;
            while (k < runs.Count && runs[k].Offset == offset + count * kind.Rec) { count += runs[k].Count; k++; }
            if (best is null || count > best.Count) best = new Found(offset, count, kind.Rec);
            runIndex = k;
        }
        return best;
    }

    private static readonly string[] TableNames =
    {
        "stringLiteral", "stringLiteralData", "string", "events", "properties", "methods", "parameterDefaultValues", "fieldDefaultValues",
        "fieldAndParameterDefaultValueData", "fieldMarshaledSizes", "parameters", "fields", "genericParameters", "genericParameterConstraints",
        "genericContainers", "nestedTypes", "interfaces", "vtableMethods", "interfaceOffsets", "typeDefinitions", "images", "assemblies",
        "fieldRefs", "referencedAssemblies", "attributeData", "attributeDataRange", "unresolvedVirtualCallParameterTypes",
        "unresolvedVirtualCallParameterRanges", "windowsRuntimeTypeNames", "windowsRuntimeStrings", "exportedTypeDefinitions",
    };

    private const int T_StringLiteral = 0, T_StringLiteralData = 1, T_String = 2, T_Events = 3, T_Properties = 4, T_Methods = 5,
        T_ParamDefaults = 6, T_FieldDefaults = 7, T_DefaultData = 8, T_Marshaled = 9, T_Parameters = 10, T_Fields = 11,
        T_GenericParams = 12, T_Constraints = 13, T_GenericContainers = 14, T_Nested = 15, T_Interfaces = 16, T_Vtable = 17,
        T_InterfaceOffsets = 18, T_TypeDefs = 19, T_Images = 20, T_Assemblies = 21, T_FieldRefs = 22, T_RefAssemblies = 23,
        T_AttributeData = 24, T_AttributeRanges = 25;

    public static bool NeedsRepair(byte[] metadataBytes)
    {
        var parsed = MetadataParser.Parse(metadataBytes);
        return !parsed.IsOk || NamesLookDamaged(parsed.Value!);
    }

    private static bool NamesLookDamaged(Il2CppMetadata metadata)
    {
        int sampled = Math.Min(metadata.Types.Length, 200), damaged = 0;
        for (int i = 0; i < sampled; i++)
            if (metadata.TypeName(i).Any(c => c < 0x20 || c > 0x7E)) damaged++;
        return sampled > 0 && damaged * 2 > sampled;
    }

    public static Result<(byte[] Data, MetadataRecoveryReport Report)> Recover(byte[] original, IProgress<string>? progress = null)
    {
        try
        {
            return RecoverCore(original, progress);
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException or InvalidDataException)
        {
            return Result<(byte[], MetadataRecoveryReport)>.Fail($"damaged metadata could not be repaired: {exception.Message}");
        }
    }

    private static Result<(byte[] Data, MetadataRecoveryReport Report)> RecoverCore(byte[] original, IProgress<string>? progress)
    {
        var report = new MetadataRecoveryReport();
        if (original.Length < 4096) return Result<(byte[], MetadataRecoveryReport)>.Fail($"file is too small to be global-metadata.dat: {original.Length} bytes");
        var metadataBytes = (byte[])original.Clone();
        int wordCount = metadataBytes.Length / 4;
        var words = new uint[wordCount];
        Buffer.BlockCopy(metadataBytes, 0, words, 0, wordCount * 4);

        progress?.Report("Looking for the string literal table...");
        int litTable = -1, litCount = 0;
        long litBytes = 0, budget = 20_000_000;
        for (int tableStart = 0; tableStart < Math.Min(metadataBytes.Length - 64, 1 << 17); tableStart += 4)
        {
            int count = 0;
            uint expect = 0;
            while (tableStart + 8 * (count + 1) <= metadataBytes.Length && budget-- > 0)
            {
                uint len = BinaryPrimitives.ReadUInt32LittleEndian(metadataBytes.AsSpan(tableStart + 8 * count));
                uint idx = BinaryPrimitives.ReadUInt32LittleEndian(metadataBytes.AsSpan(tableStart + 8 * count + 4));
                if (idx != expect || len > 8_000_000) break;
                expect += len;
                count++;
            }
            if (count > litCount) { litCount = count; litTable = tableStart; litBytes = expect; }
        }
        if (litCount < 16) return Result<(byte[], MetadataRecoveryReport)>.Fail("string literal table not found; only metadata versions 29 and 31 can be repaired");
        int litStart = litTable + litCount * 8;
        int heapGuess = Align8(litStart + litBytes);
        report.Add($"string literal table at 0x{litTable:X} ({litCount:N0} literals, {litBytes:N0} bytes of text)");

        progress?.Report("Locating the numeric tables...");
        Found? types = FindTable(words, Kinds[0]);
        Found? m32 = FindTable(words, Kinds[1]), m36 = FindTable(words, Kinds[2]);
        Found? methods = (m36?.Count ?? 0) >= (m32?.Count ?? 0) ? m36 : m32;
        bool v31 = methods is not null && methods.Rec == 36;
        Found? fields = FindTable(words, Kinds[3]);
        Found? parameters = FindTable(words, Kinds[4]);
        Found? properties = FindTable(words, Kinds[5]);
        Found? events = FindTable(words, Kinds[6]);
        if (types is null || methods is null || fields is null || parameters is null)
            return Result<(byte[], MetadataRecoveryReport)>.Fail("type, method, field and parameter tables not found; only metadata versions 29 and 31 can be repaired");
        report.Add($"{types.Count:N0} types, {methods.Count:N0} methods, {fields.Count:N0} fields, {parameters.Count:N0} parameters located by their tokens");

        var tables = new (int Off, int Size)[TableNames.Length + 0];
        for (int i = 0; i < tables.Length; i++) tables[i] = (0, 0);
        tables[T_StringLiteral] = (litTable, litCount * 8);
        tables[T_StringLiteralData] = (litStart, heapGuess - litStart);

        int firstPlain = new[] { events?.Offset, properties?.Offset, methods.Offset }.Where(o => o.HasValue).Min()!.Value;
        tables[T_Events] = events is null ? (firstPlain, 0) : (events.Offset, events.Size);
        tables[T_Properties] = properties is null ? (methods.Offset, 0) : (properties.Offset, properties.Size);
        tables[T_Methods] = (methods.Offset, methods.Size);
        tables[T_Parameters] = (parameters.Offset, parameters.Size);
        tables[T_Fields] = (fields.Offset, fields.Size);
        tables[T_TypeDefs] = (types.Offset, types.Size);

        var typeRecords = new TypeRec[types.Count];
        for (int i = 0; i < typeRecords.Length; i++) typeRecords[i] = TypeRec.Read(metadataBytes, types.Offset + i * 88);

        int Max(Func<TypeRec, long> f) => (int)Math.Min(typeRecords.Select(f).DefaultIfEmpty(0).Max(), int.MaxValue / 16);

        int afterMethods = methods.End;
        DeriveDefaultValueTables(metadataBytes, words, tables, afterMethods, parameters.Offset, fields.Count, parameters.Count, report);

        int gStart = fields.End, gEnd = types.Offset;
        int nested = Max(t => (long)t.NestedStart + t.NestedCount) * 4;
        int ifaces = Max(t => (long)t.InterfacesStart + t.InterfacesCount) * 4;
        int vtable = Max(t => (long)t.VtableStart + t.VtableCount) * 4;
        int ioffs = Max(t => (long)t.InterfaceOffsetsStart + t.InterfaceOffsetsCount) * 8;
        int containers = Max(t => (long)t.GenericContainer + 1);

        for (int i = 0; i < methods.Count; i++)
        {
            int gc = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(methods.Offset + i * methods.Rec + (v31 ? 20 : 16)));
            if (gc >= containers) containers = gc + 1;
        }
        int gpCount = 0;
        int constraintCount = 0;
        int gapSize = gEnd - gStart;
        int rest = nested + ifaces + vtable + ioffs;
        int genericBytes = gapSize - rest;
        int containerBytes = containers * 16;
        int paramPlusConstraint = genericBytes - containerBytes;
        if (genericBytes >= 0 && paramPlusConstraint >= 0)
        {
            int containersAt = gStart + paramPlusConstraint;
            gpCount = ContainersParameterCount(metadataBytes, containersAt, containers);
            if (gpCount >= 0 && gpCount * 16 <= paramPlusConstraint)
            {
                constraintCount = (paramPlusConstraint - gpCount * 16) / 4;
                int position = gStart;
                tables[T_GenericParams] = (position, gpCount * 16); position += gpCount * 16;
                tables[T_Constraints] = (position, constraintCount * 4); position += constraintCount * 4;
                tables[T_GenericContainers] = (position, containerBytes); position += containerBytes;
                tables[T_Nested] = (position, nested); position += nested;
                tables[T_Interfaces] = (position, ifaces); position += ifaces;
                tables[T_Vtable] = (position, vtable); position += vtable;
                tables[T_InterfaceOffsets] = (position, ioffs); position += ioffs;
                report.Add($"generic, nested, interface and vtable tables placed exactly ({gpCount:N0} generic parameters)");
            }
            else report.Add("the generic parameter tables could not be told apart; generic type information is incomplete");
        }
        else report.Add("the tables between fields and types do not add up; interface and generic information is incomplete");

        int imageCount = DeriveImages(metadataBytes, tables, types.End, typeRecords.Length, report);
        DeriveTail(metadataBytes, tables, imageCount, report);

        progress?.Report("Decrypting strings...");
        int heapEnd = firstPlain;
        var litCipher = DetectCipher(metadataBytes, litStart, heapGuess, out double litScore);
        if (litCipher is { } lc)
        {
            lc.Apply(metadataBytes, litStart, heapGuess - litStart);
            if (!lc.IsIdentity) report.Add($"string literals decrypted ({lc}, text score {litScore:P0})");
        }
        else report.Add("the string literals use an unknown cipher and stay unreadable");

        var heapCipher = DetectCipher(metadataBytes, heapGuess, heapEnd, out double heapScore);
        int heapStart = heapGuess;
        if (heapCipher is { } hc)
        {
            hc.Apply(metadataBytes, heapGuess, heapEnd - heapGuess);
            if (!hc.IsIdentity) report.Add($"identifier names decrypted ({hc}, text score {heapScore:P0})");
            heapStart = CalibrateHeapStart(metadataBytes, heapGuess, heapEnd, tables, report);
        }
        else report.Add("the identifier heap uses an unknown cipher; types and members get generated names");

        tables[T_String] = (heapStart, heapEnd - heapStart);

        FillRemaining(metadataBytes, tables);

        var header = new byte[8 + 8 * TableNames.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(header, Sanity);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), v31 ? 31 : 29);
        for (int i = 0; i < TableNames.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8 + 8 * i), tables[i].Off);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12 + 8 * i), tables[i].Size);
        }
        if (litTable < header.Length) return Result<(byte[], MetadataRecoveryReport)>.Fail("string literal table overlaps the header; the metadata is damaged in an unknown way");
        Array.Clear(metadataBytes, 0, litTable);
        Array.Copy(header, metadataBytes, header.Length);
        if (metadataBytes.AsSpan().SequenceEqual(original)) return Result<(byte[], MetadataRecoveryReport)>.Fail("metadata needs no repair");
        var parsed = MetadataParser.Parse(metadataBytes);
        if (!parsed.IsOk) return Result<(byte[], MetadataRecoveryReport)>.Fail($"repaired metadata does not parse: {parsed.Error}");
        report.Add($"header rebuilt for metadata version {(v31 ? 31 : 29)}");
        report.Recovered = true;
        return Result<(byte[], MetadataRecoveryReport)>.Ok((metadataBytes, report));
    }

    private readonly record struct TypeRec(
        int GenericContainer, int FieldStart, int MethodStart, int NestedStart, int InterfacesStart, int VtableStart, int InterfaceOffsetsStart,
        int MethodCount, int PropertyCount, int FieldCount, int EventCount, int NestedCount, int VtableCount, int InterfacesCount, int InterfaceOffsetsCount)
    {
        public static TypeRec Read(byte[] metadataBytes, int offset)
        {
            int I(int off) => BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + off));
            int U(int off) => BinaryPrimitives.ReadUInt16LittleEndian(metadataBytes.AsSpan(offset + off));
            return new TypeRec(I(24), I(32), I(36), I(48), I(52), I(56), I(60), U(64), U(66), U(68), U(70), U(72), U(74), U(76), U(78));
        }
    }

    private static int ContainersParameterCount(byte[] metadataBytes, int at, int containers)
    {
        int max = 0;
        for (int i = 0; i < containers; i++)
        {
            int offset = at + i * 16;
            if (offset + 16 > metadataBytes.Length) return -1;
            int argc = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + 4));
            int start = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + 12));
            int isMethod = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + 8));
            if (argc < 0 || argc > 64 || start < 0 || isMethod is < 0 or > 1) return -1;
            max = Math.Max(max, start + argc);
        }
        return max;
    }

    private static void DeriveDefaultValueTables(byte[] metadataBytes, uint[] words, (int Off, int Size)[] tables, int start, int end, int fieldCount, int paramCount, MetadataRecoveryReport report)
    {
        if (end <= start) { tables[T_ParamDefaults] = (start, 0); tables[T_FieldDefaults] = (start, 0); tables[T_DefaultData] = (start, 0); tables[T_Marshaled] = (end, 0); return; }

        int Chain(int from, int limitIndex)
        {
            int count = 0;
            long prev = -1, prevData = -1;
            while (from + (count + 1) * 12 <= end)
            {
                int offset = from + count * 12;
                int index = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset));
                int type = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + 4));
                int data = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + 8));
                if (index <= prev || index >= limitIndex || type < 0 || type > 1_000_000 || data < -1 || (data >= 0 && data < prevData)) break;
                prev = index;
                if (data >= 0) prevData = data;
                count++;
            }
            return count;
        }

        int pdv = Chain(start, paramCount);
        int fdvStart = start + pdv * 12;
        int fdv = Chain(fdvStart, fieldCount);
        int blobStart = Align8(fdvStart + fdv * 12);

        int marshaled = 0;
        long next = long.MaxValue;
        while (end - (marshaled + 1) * 12 >= blobStart)
        {
            int entryOffset = end - (marshaled + 1) * 12;
            int entryIndex = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(entryOffset));
            int type = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(entryOffset + 4));
            int size = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(entryOffset + 8));
            if (entryIndex >= next || entryIndex < 0 || entryIndex >= fieldCount || type < 0 || type > 1_000_000 || size < 0 || size > 1 << 20) break;
            next = entryIndex;
            marshaled++;
        }
        int marshaledStart = end - marshaled * 12;
        tables[T_ParamDefaults] = (start, pdv * 12);
        tables[T_FieldDefaults] = (fdvStart, fdv * 12);
        tables[T_DefaultData] = (blobStart, Math.Max(0, marshaledStart - blobStart));
        tables[T_Marshaled] = (marshaledStart, marshaled * 12);
        report.Add($"{pdv:N0} parameter and {fdv:N0} field default values located");
    }

    private static int DeriveImages(byte[] metadataBytes, (int Off, int Size)[] tables, int start, int typeCount, MetadataRecoveryReport report)
    {
        int count = 0;
        long expect = 0;
        while (start + (count + 1) * 40 <= metadataBytes.Length)
        {
            int offset = start + count * 40;
            int typeStart = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + 8));
            int typeCnt = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(offset + 12));
            if (typeStart != expect || typeCnt < 0 || typeCnt > typeCount) break;
            expect += typeCnt;
            count++;
            if (expect == typeCount) break;
        }
        if (count > 0 && expect == typeCount)
        {
            tables[T_Images] = (start, count * 40);
            tables[T_Assemblies] = (start + count * 40, count * 64);
            report.Add($"{count} assemblies located");
            return count;
        }
        report.Add("the assembly table could not be located; types are grouped without assembly names");
        return 0;
    }

    private static int CalibrateHeapStart(byte[] metadataBytes, int guess, int heapEnd, (int Off, int Size)[] tables, MetadataRecoveryReport report)
    {
        var (to, tsize) = tables[T_TypeDefs];
        int records = Math.Min(tsize / 88, 400);
        if (records < 8) return guess;
        int bestShift = 0, bestScore = -1;
        for (int shift = -16; shift <= 64; shift++)
        {
            int score = 0;
            for (int i = 0; i < records; i++)
            {
                int name = BinaryPrimitives.ReadInt32LittleEndian(metadataBytes.AsSpan(to + i * 88));
                int position = guess + shift + name;
                if (name < 0 || position <= 0 || position + 2 >= heapEnd) continue;

                bool startOk = position == guess + shift || metadataBytes[position - 1] == 0;
                int e = position;
                while (e < heapEnd && metadataBytes[e] != 0 && e - position < 200 && (char.IsLetterOrDigit((char)metadataBytes[e]) || metadataBytes[e] is (byte)'_' or (byte)'<' or (byte)'>' or (byte)'`' or (byte)'.' or (byte)'$' or (byte)'|')) e++;
                if (startOk && e > position && e < heapEnd && metadataBytes[e] == 0) score++;
            }
            if (score > bestScore) { bestScore = score; bestShift = shift; }
        }
        if (bestShift != 0) report.Add($"identifier heap start corrected by {bestShift} bytes");
        return guess + bestShift;
    }

    private static int Align8(long value) => (int)((value + 7) & ~7L);

    private static void FillRemaining(byte[] metadataBytes, (int Off, int Size)[] tables)
    {
        int end = tables.Where(t => t.Size > 0).Select(t => t.Off + t.Size).DefaultIfEmpty(0).Max();
        for (int i = 0; i < tables.Length; i++)
            if (tables[i].Size == 0 && (tables[i].Off <= 0 || tables[i].Off > metadataBytes.Length)) tables[i] = (Math.Min(end, metadataBytes.Length), 0);
    }
}
