using System.Buffers.Binary;

namespace CppSpy.Core;

public sealed record Section(
    string Name, ulong Addr, ulong Offset, ulong Size, string Type, string Flags)
{
    public bool IsExec => Flags.Contains('X');
    public bool IsAlloc => Flags.Contains('A');
    public bool HasFileData => Type != "NOBITS";
}

public sealed record Segment(
    string Type, ulong Addr, ulong Offset, ulong FileSize, ulong MemSize, string Flags)
{
    public bool IsExec => Flags.Contains('X');
}

public enum SymbolKind { Function, Object, Other }

public sealed record Symbol(string Name, ulong Addr, ulong Size, SymbolKind Kind)
{
    public string? Demangled { get; set; }
    public string DisplayName => Demangled ?? Name;

    public string? Library { get; init; }

    public ulong GotAddr { get; init; }

    public ulong PltAddr { get; set; }
}

public enum StringEncoding { Utf8, Utf16Le }

public sealed record DetectedString(ulong Addr, ulong Offset, string Text, StringEncoding Encoding);

public sealed record Instruction(ulong Addr, byte[] Bytes, string Mnemonic, string OpStr)
{
    public string Comment { get; set; } = "";

    public uint Word => Bytes.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(Bytes) : 0;
}

public enum EdgeKind { Fallthrough, Unconditional, ConditionalTrue, ConditionalFalse, Indirect }

public sealed record BlockEdge(ulong Target, EdgeKind Kind);

public sealed record BasicBlock(ulong Start, ulong End, IReadOnlyList<BlockEdge> Edges)
{
    public IReadOnlyList<Instruction> Instructions { get; init; } = Array.Empty<Instruction>();
}

public enum XRefKind { Call, Jump, Data }

public sealed record XRef(ulong Src, ulong Dst, XRefKind Kind);

public sealed class Function
{
    public required ulong Addr { get; init; }
    public ulong Size { get; set; }
    public required string Name { get; set; }
    public string? Demangled { get; set; }
    public string? UserName { get; set; }
    public string? Note { get; set; }
    public bool FromSymbol { get; init; }
    public bool IsPlt { get; init; }
    public ulong Lsda { get; set; }
    public List<string> Aliases { get; } = new();

    public int Il2CppMethod { get; set; } = -1;

    public int Il2CppGeneric { get; set; } = -1;

    private List<Instruction>? _instructions;
    private List<BasicBlock>? _blocks;
    private Dictionary<ulong, IReadOnlyList<ulong>>? _jumpTables;

    public List<Instruction> Instructions => _instructions ??= new();
    public List<BasicBlock> BasicBlocks => _blocks ??= new();
    public Dictionary<ulong, IReadOnlyList<ulong>> JumpTables => _jumpTables ??= new();
    public bool IsDisassembled => _instructions is { Count: > 0 };
    public string? PseudoC { get; set; }

    public string DisplayName => UserName ?? Demangled ?? Name;

    public void AddAlias(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)
            || string.Equals(name, Name, StringComparison.Ordinal)
            || string.Equals(name, Demangled, StringComparison.Ordinal)
            || string.Equals(name, UserName, StringComparison.Ordinal)
            || Aliases.Contains(name, StringComparer.Ordinal))
            return;
        Aliases.Add(name);
    }

    public ulong End => Addr + Size;
    public bool Contains(ulong address) => address >= Addr && address < End;
}

public sealed class XRefIndex
{
    private ulong[] _src = new ulong[1024], _dst = new ulong[1024];
    private byte[] _kind = new byte[1024];
    private int _count;

    private ulong[] _dstSorted = Array.Empty<ulong>(), _srcOfDst = Array.Empty<ulong>();
    private byte[] _kindOfDst = Array.Empty<byte>();

    public int Count => _count;

    public void Add(ulong source, ulong destination, XRefKind kind)
    {
        if (_count == _src.Length)
        {
            int newCapacity = _src.Length * 2;
            Array.Resize(ref _src, newCapacity);
            Array.Resize(ref _dst, newCapacity);
            Array.Resize(ref _kind, newCapacity);
        }
        _src[_count] = source;
        _dst[_count] = destination;
        _kind[_count] = (byte)kind;
        _count++;
    }

    public void Add(XRef xRef) => Add(xRef.Src, xRef.Dst, xRef.Kind);

    internal static XRefIndex Merge(IReadOnlyList<XRefIndex> parts)
    {
        int total = 0;
        foreach (var part in parts) total += part._count;
        var index = new XRefIndex
        {
            _src = new ulong[total],
            _dst = new ulong[total],
            _kind = new byte[total],
            _count = total,
        };
        int at = 0;
        foreach (var part in parts)
        {
            Array.Copy(part._src, 0, index._src, at, part._count);
            Array.Copy(part._dst, 0, index._dst, at, part._count);
            Array.Copy(part._kind, 0, index._kind, at, part._count);
            at += part._count;
        }

        for (int i = 1; i < total; i++)
        {
            if (index._src[i] >= index._src[i - 1]) continue;
            var fallback = new XRefIndex();
            foreach (var part in parts)
                foreach (var xRef in part.FromRange(0, ulong.MaxValue)) fallback.Add(xRef);
            fallback.Freeze();
            return fallback;
        }

        var runs = parts.Where(p => p._count > 0)
            .Select(p => (Dst: p._dstSorted, Src: p._srcOfDst, Kind: p._kindOfDst))
            .ToArray();
        while (runs.Length > 1)
        {
            var next = new (ulong[] Dst, ulong[] Src, byte[] Kind)[(runs.Length + 1) / 2];
            var current = runs;
            Parallel.For(0, next.Length, i =>
            {
                int left = 2 * i, right = left + 1;
                next[i] = right < current.Length ? MergeByDestination(current[left], current[right]) : current[left];
            });
            runs = next;
        }
        if (runs.Length == 1)
        {
            index._dstSorted = runs[0].Dst;
            index._srcOfDst = runs[0].Src;
            index._kindOfDst = runs[0].Kind;
        }
        else
        {
            index._dstSorted = Array.Empty<ulong>();
            index._srcOfDst = Array.Empty<ulong>();
            index._kindOfDst = Array.Empty<byte>();
        }
        return index;
    }

    private static (ulong[] Dst, ulong[] Src, byte[] Kind) MergeByDestination(
        (ulong[] Dst, ulong[] Src, byte[] Kind) left,
        (ulong[] Dst, ulong[] Src, byte[] Kind) right)
    {
        int n = left.Dst.Length + right.Dst.Length;
        var dst = new ulong[n];
        var src = new ulong[n];
        var kind = new byte[n];
        int a = 0, b = 0, k = 0;
        while (a < left.Dst.Length || b < right.Dst.Length)
        {
            bool takeLeft = b >= right.Dst.Length || (a < left.Dst.Length && left.Dst[a] <= right.Dst[b]);
            var (from, at) = takeLeft ? (left, a++) : (right, b++);
            dst[k] = from.Dst[at];
            src[k] = from.Src[at];
            kind[k] = from.Kind[at];
            k++;
        }
        return (dst, src, kind);
    }

    internal XRefIndex Replace(IReadOnlyList<(ulong Start, ulong End)> ranges, XRefIndex part)
    {
        bool Removed(ulong source)
        {
            int low = 0, high = ranges.Count - 1;
            while (low <= high)
            {
                int middle = (low + high) >>> 1;
                if (source < ranges[middle].Start) high = middle - 1;
                else if (source >= ranges[middle].End) low = middle + 1;
                else return true;
            }
            return false;
        }

        int kept = 0;
        for (int i = 0; i < _src.Length; i++)
            if (!Removed(_src[i])) kept++;
        var bySource = (Key: new ulong[kept], Other: new ulong[kept], Kind: new byte[kept]);
        var byDestination = (Key: new ulong[kept], Other: new ulong[kept], Kind: new byte[kept]);
        Parallel.Invoke(
            () =>
            {
                int at = 0;
                for (int i = 0; i < _src.Length; i++)
                    if (!Removed(_src[i])) (bySource.Key[at], bySource.Other[at], bySource.Kind[at++]) = (_src[i], _dst[i], _kind[i]);
                bySource = MergeByDestination(bySource, (part._src, part._dst, part._kind));
            },
            () =>
            {
                int at = 0;
                for (int i = 0; i < _dstSorted.Length; i++)
                    if (!Removed(_srcOfDst[i])) (byDestination.Key[at], byDestination.Other[at], byDestination.Kind[at++]) = (_dstSorted[i], _srcOfDst[i], _kindOfDst[i]);
                byDestination = MergeByDestination(byDestination, (part._dstSorted, part._srcOfDst, part._kindOfDst));
            });
        return new XRefIndex
        {
            _src = bySource.Key,
            _dst = bySource.Other,
            _kind = bySource.Kind,
            _count = bySource.Key.Length,
            _dstSorted = byDestination.Key,
            _srcOfDst = byDestination.Other,
            _kindOfDst = byDestination.Kind,
        };
    }

    public void Freeze()
    {
        Array.Resize(ref _src, _count);
        Array.Resize(ref _dst, _count);
        Array.Resize(ref _kind, _count);

        bool sorted = true;
        for (int i = 1; i < _count && sorted; i++) sorted = _src[i] >= _src[i - 1];
        if (!sorted)
        {
            var order = new int[_count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort((ulong[])_src.Clone(), order);
            var sortedSources = new ulong[_count]; var sortedDestinations = new ulong[_count]; var sortedKinds = new byte[_count];
            for (int i = 0; i < _count; i++) { sortedSources[i] = _src[order[i]]; sortedDestinations[i] = _dst[order[i]]; sortedKinds[i] = _kind[order[i]]; }
            (_src, _dst, _kind) = (sortedSources, sortedDestinations, sortedKinds);
        }

        var dstOrder = new int[_count];
        for (int i = 0; i < dstOrder.Length; i++) dstOrder[i] = i;
        _dstSorted = (ulong[])_dst.Clone();
        Array.Sort(_dstSorted, dstOrder);
        _srcOfDst = new ulong[_count];
        _kindOfDst = new byte[_count];
        for (int i = 0; i < _count; i++) { _srcOfDst[i] = _src[dstOrder[i]]; _kindOfDst[i] = _kind[dstOrder[i]]; }
    }

    private static int LowerBound(ulong[] values, ulong key)
    {
        int low = 0, high = values.Length;
        while (low < high)
        {
            int middle = (low + high) >>> 1;
            if (values[middle] < key) low = middle + 1; else high = middle;
        }
        return low;
    }

    public IReadOnlyList<XRef> To(ulong destination)
    {
        var list = new List<XRef>();
        for (int i = LowerBound(_dstSorted, destination); i < _dstSorted.Length && _dstSorted[i] == destination; i++)
            list.Add(new XRef(_srcOfDst[i], destination, (XRefKind)_kindOfDst[i]));
        return list;
    }

    public IReadOnlyList<XRef> From(ulong source)
    {
        var list = new List<XRef>();
        for (int i = LowerBound(_src, source); i < _src.Length && _src[i] == source; i++)
            list.Add(new XRef(source, _dst[i], (XRefKind)_kind[i]));
        return list;
    }

    public IEnumerable<XRef> FromRange(ulong start, ulong end)
    {
        for (int i = LowerBound(_src, start); i < _src.Length && _src[i] < end; i++)
            yield return new XRef(_src[i], _dst[i], (XRefKind)_kind[i]);
    }
}

public sealed class RelocationTable
{
    private readonly ulong[] _offsets;
    private readonly ulong[] _values;

    public static readonly RelocationTable Empty = new(Array.Empty<ulong>(), Array.Empty<ulong>());

    public RelocationTable(ulong[] offsets, ulong[] values)
    {
        if (!IsSorted(offsets)) Array.Sort(offsets, values);
        _offsets = offsets;
        _values = values;
    }

    public bool TryGet(ulong slot, out ulong value)
    {
        int i = Array.BinarySearch(_offsets, slot);
        if (i < 0) { value = 0; return false; }
        value = _values[i];
        return true;
    }

    public List<ulong> SlotsOf(IReadOnlySet<ulong> targets)
    {
        var slots = new List<ulong>();
        for (int i = 0; i < _values.Length; i++)
            if (targets.Contains(_values[i])) slots.Add(_offsets[i]);
        return slots;
    }

    private static bool IsSorted(ulong[] values)
    {
        for (int i = 1; i < values.Length; i++) if (values[i] < values[i - 1]) return false;
        return true;
    }
}

public sealed record JniEntry(ulong Addr, string SymbolName, string Description, bool IsOnLoad);

public sealed record Patch(long Offset, byte[] Original, byte[] Replacement);

public sealed class BinaryImage
{
    public required string Path { get; init; }
    public string Arch { get; init; } = "arm64-v8a";
    public bool IsArm64 => Arch == "arm64-v8a";
    public ulong BaseAddr { get; init; }
    public string? SoName { get; init; }
    public required IReadOnlyList<Section> Sections { get; init; }
    public required IReadOnlyList<Segment> Segments { get; init; }
    public required IReadOnlyList<Symbol> Imports { get; init; }
    public required IReadOnlyList<Symbol> Exports { get; init; }

    public string Sha256 { get; init; } = "";

    public IReadOnlyList<string> Libraries { get; init; } = Array.Empty<string>();

    public required byte[] Raw { get; init; }

    public IReadOnlyList<Symbol> DefinedSymbols { get; init; } = Array.Empty<Symbol>();

    public RelocationTable Relocations { get; init; } = RelocationTable.Empty;

    public IReadOnlyDictionary<ulong, Symbol> GotSlots { get; init; } = new Dictionary<ulong, Symbol>();

    public IReadOnlyList<string> LoadWarnings { get; init; } = Array.Empty<string>();

    private List<Function> _functions = new();
    private List<DetectedString> _strings = new();

    public Il2Cpp.Il2CppProgram? Il2Cpp { get; set; }

    public Func<ulong, string?>? Labeler { get; set; }

    public List<Function> Functions
    {
        get => _functions;
        set { _functions = value; _sortedFunctions = null; }
    }

    public List<DetectedString> Strings
    {
        get => _strings;
        set { _strings = value; _stringsByAddr = null; _sortedStrings = null; }
    }
    public XRefIndex XRefs { get; set; } = new();
    public List<JniEntry> JniEntries { get; set; } = new();
    public List<Patch> Patches { get; } = new();
    internal List<(ulong Start, ulong End)> ChangedCode { get; } = new();

    public Dictionary<ulong, string> Comments { get; } = new();

    private Dictionary<ulong, DetectedString>? _stringsByAddr;
    private DetectedString[]? _sortedStrings;
    private Function[]? _sortedFunctions;
    private Segment[]? _loads;

    private Segment[] Loads => _loads ??= Segments.Where(segment => segment.Type == "LOAD").ToArray();

    public ulong? VaddrToOffset(ulong address)
    {
        foreach (var segment in Loads)
            if (address >= segment.Addr && address < segment.Addr + segment.FileSize)
                return segment.Offset + (address - segment.Addr);
        return null;
    }

    public ulong? OffsetToVaddr(ulong offset)
    {
        foreach (var segment in Loads)
            if (offset >= segment.Offset && offset < segment.Offset + segment.FileSize)
                return segment.Addr + (offset - segment.Offset);
        return null;
    }

    public ReadOnlyMemory<byte>? ReadAt(ulong address, int size)
    {
        if (VaddrToOffset(address) is not { } fileOffset || fileOffset >= (ulong)Raw.Length) return null;
        int readSize = (int)Math.Min((ulong)size, (ulong)Raw.Length - fileOffset);
        return new ReadOnlyMemory<byte>(Raw, (int)fileOffset, readSize);
    }

    public Function? FunctionAt(ulong address)
    {
        var sorted = _sortedFunctions ??= Functions.OrderBy(f => f.Addr).ToArray();
        int low = 0, high = sorted.Length - 1, bestIndex = -1;
        while (low <= high)
        {
            int middle = (low + high) >>> 1;
            if (sorted[middle].Addr <= address) { bestIndex = middle; low = middle + 1; } else high = middle - 1;
        }
        return bestIndex >= 0 && (sorted[bestIndex].Contains(address) || sorted[bestIndex].Addr == address) ? sorted[bestIndex] : null;
    }

    public Section? SectionAt(ulong address)
    {
        foreach (var section in Sections)
            if (section.IsAlloc && address >= section.Addr && address < section.Addr + section.Size) return section;
        return null;
    }

    public DetectedString[] SortedStrings => _sortedStrings ??= Strings.OrderBy(detected => detected.Addr).ToArray();

    public DetectedString? StringAt(ulong address)
    {
        _stringsByAddr ??= Strings.GroupBy(s => s.Addr).ToDictionary(g => g.Key, g => g.First());
        return _stringsByAddr.GetValueOrDefault(address);
    }

    public string? Describe(ulong address)
    {
        if (Labeler?.Invoke(address) is { } label) return label;
        if (FunctionAt(address) is { } function)
            return address == function.Addr ? function.DisplayName : $"{function.DisplayName}+0x{address - function.Addr:X}";
        if (StringAt(address) is { } detectedString) return "\"" + Preview(detectedString.Text) + "\"";
        if (GotSlots.TryGetValue(address, out var importSymbol)) return $"{importSymbol.DisplayName}@GOT";
        if (SectionAt(address) is { Name.Length: > 0 } section) return $"{section.Name}+0x{address - section.Addr:X}";
        return null;
    }

    private static string Preview(string text)
    {
        string escaped = text.Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
        return escaped.Length <= 60 ? escaped : escaped[..60] + "...";
    }
}
