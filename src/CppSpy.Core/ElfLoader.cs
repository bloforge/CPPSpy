using CppSpy.Core.Analysis;
using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core;

public static class ElfLoader
{
    private const ushort EM_AARCH64 = 183, EM_X86_64 = 62;
    private const int SHN_XINDEX = 0xFFFF;
    private const ulong SHF_ALLOC = 2, SHF_EXECINSTR = 4;
    private const uint SHT_SYMTAB = 2, SHT_RELA = 4, SHT_DYNAMIC = 6, SHT_NOBITS = 8, SHT_DYNSYM = 11,
                       SHT_GNU_VERNEED = 0x6ffffffe, SHT_GNU_VERSYM = 0x6fffffff;
    private const long DT_NEEDED = 1, DT_SONAME = 14, DT_HASH = 4, DT_STRTAB = 5, DT_SYMTAB = 6, DT_RELA = 7,
                       DT_RELASZ = 8, DT_STRSZ = 10, DT_JMPREL = 23, DT_PLTRELSZ = 2, DT_GNU_HASH = 0x6ffffef5,
                       DT_RELRSZ = 35, DT_RELR = 36, DT_ANDROID_RELA = 0x60000011, DT_ANDROID_RELASZ = 0x60000012,
                       DT_ANDROID_RELR = 0x6fffe000, DT_ANDROID_RELRSZ = 0x6fffe001;
    private const uint R_AARCH64_ABS64 = 257, R_AARCH64_GLOB_DAT = 1025, R_AARCH64_JUMP_SLOT = 1026, R_AARCH64_RELATIVE = 1027;
    private const uint R_X86_64_64 = 1, R_X86_64_GLOB_DAT = 6, R_X86_64_JUMP_SLOT = 7, R_X86_64_RELATIVE = 8;
    private const int MaxSymbols = 2_000_000;

    public static Result<BinaryImage> Load(string path)
    {
        byte[] raw;
        try { raw = File.ReadAllBytes(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<BinaryImage>.Fail($"failed to read {PathDisplay.Mask(path)}: {exception.Message}");
        }
        return Load(raw, path);
    }

    public static Result<BinaryImage> Load(byte[] raw, string path)
    {
        try { return Parse(raw, path); }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or OverflowException or InvalidDataException)
        {
            return Result<BinaryImage>.Fail($"malformed ELF: {exception.Message}");
        }
    }

    private static Result<BinaryImage> Parse(byte[] raw, string path)
    {
        if (raw.Length < 64 || raw[0] != 0x7F || raw[1] != 'E' || raw[2] != 'L' || raw[3] != 'F')
            return Result<BinaryImage>.Fail($"{PathDisplay.Mask(path)} is not an ELF file");
        if (raw[4] == 1) return Result<BinaryImage>.Fail("this is a 32-bit library; open the arm64-v8a one instead");
        if (raw[4] != 2) return Result<BinaryImage>.Fail("only 64-bit ELF files are supported");
        if (raw[5] != 1) return Result<BinaryImage>.Fail("only little-endian ELF files are supported");
        ushort machine = U16(raw, 0x12);
        if (machine is not (EM_AARCH64 or EM_X86_64))
            return Result<BinaryImage>.Fail($"not an arm64-v8a or x86_64 library (e_machine={machine}, expected 183 or 62)");
        string arch = machine == EM_X86_64 ? "x86_64" : "arm64-v8a";

        ulong programHeaderOffset = U64(raw, 0x20), sectionHeaderOffset = U64(raw, 0x28);
        int programHeaderEntrySize = U16(raw, 0x36), programHeaderCount = U16(raw, 0x38);
        int sectionHeaderEntrySize = U16(raw, 0x3A), sectionHeaderCount = U16(raw, 0x3C), sectionNameIndex = U16(raw, 0x3E);

        var warnings = new List<string>();
        var segments = ParseSegments(raw, programHeaderOffset, programHeaderEntrySize, programHeaderCount, warnings);
        if (!segments.Any(s => s.Type == "LOAD")) return Result<BinaryImage>.Fail($"{PathDisplay.Mask(path)} has no loadable segments");
        var rawSections = Optional(warnings, "section headers", new List<RawSection>(),
            () => ParseSectionHeaders(raw, sectionHeaderOffset, sectionHeaderEntrySize, sectionHeaderCount, warnings));
        if (sectionNameIndex == SHN_XINDEX && rawSections.Count > 0) sectionNameIndex = (int)rawSections[0].Link;
        if (rawSections.Count > 0 && FirstForgedSection(raw, rawSections, segments) is { } forged)
        {
            warnings.Add($"section headers do not match the program headers (section {forged}), using segments instead");
            rawSections.Clear();
        }
        var sections = ReadSections(raw, rawSections, sectionNameIndex);
        AddMissingSections(raw, sections, segments);

        var dynamicInfo = Optional(warnings, "dynamic segment", null, () => ParseDynamicSegment(raw, segments));
        var dynamicSymbols = Optional(warnings, "dynamic symbols", new List<RawSym>(), () => ReadDynamicSymbols(raw, rawSections, segments, dynamicInfo));
        var (versionLibrary, versionSymbols) = Optional(warnings, "symbol versions", (new Dictionary<ushort, string>(), Array.Empty<ushort>()), () => ReadVersionInfo(raw, rawSections));
        var (relocations, gotSlotToSymbol) = ReadRelocations(raw, rawSections, segments, dynamicInfo, dynamicSymbols, warnings, machine);
        var (imports, exports, defined, gotSlots) = BuildSymbols(dynamicSymbols, versionSymbols, versionLibrary, gotSlotToSymbol);
        Optional(warnings, "static symbols", 0, () => { AddStaticSymbols(raw, rawSections, defined); return 0; });
        var (libraries, soname) = Optional(warnings, "needed libraries", (new List<string>(), (string?)null), () => ReadLibraries(raw, rawSections, segments, dynamicInfo));

        ulong baseAddress = segments.Where(s => s.Type == "LOAD").Select(s => s.Addr).DefaultIfEmpty(0UL).Min();

        return Result<BinaryImage>.Ok(new BinaryImage
        {
            Path = path,
            Arch = arch,
            BaseAddr = baseAddress,
            SoName = soname,
            Sections = sections,
            Segments = segments,
            Imports = imports,
            Exports = exports,
            DefinedSymbols = defined,
            GotSlots = gotSlots,
            Relocations = relocations,
            Libraries = libraries,
            LoadWarnings = warnings,
            Raw = raw,
            Sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(raw)).ToLowerInvariant(),
        });
    }

    private static T Optional<T>(List<string> warnings, string part, T fallback, Func<T> read)
    {
        try { return read(); }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or OverflowException or InvalidDataException)
        {
            warnings.Add($"ignored {part}: {exception.Message}");
            return fallback;
        }
    }

    private static int? FirstForgedSection(byte[] raw, List<RawSection> rawSections, List<Segment> segments)
    {
        for (int i = 0; i < rawSections.Count; i++)
        {
            var rawSection = rawSections[i];
            if (rawSection.Type == SHT_NOBITS || rawSection.Size == 0) continue;
            if (rawSection.Offset > (ulong)raw.Length || rawSection.Size > (ulong)raw.Length - rawSection.Offset) return i;
            if ((rawSection.Flags & SHF_ALLOC) == 0 || (rawSection.Flags & SHF_EXECINSTR) == 0) continue;
            bool mapped = segments.Any(s => s.Type == "LOAD" && rawSection.Addr >= s.Addr && rawSection.Addr - s.Addr == rawSection.Offset - s.Offset
                                            && rawSection.Addr + rawSection.Size <= s.Addr + s.FileSize);
            if (!mapped) return i;
        }
        return null;
    }

    private static List<Segment> ParseSegments(byte[] raw, ulong programHeaderOffset, int programHeaderEntrySize, int programHeaderCount, List<string> warnings)
    {
        var segments = new List<Segment>();
        if (programHeaderOffset == 0 || programHeaderCount == 0) return segments;
        if (programHeaderEntrySize < 56) throw new InvalidDataException($"program header entry too small: {programHeaderEntrySize} bytes");
        if (programHeaderOffset > (ulong)raw.Length)
        {
            warnings.Add("program header table is past end of file");
            return segments;
        }
        for (int i = 0; i < programHeaderCount; i++)
        {
            ulong entry = programHeaderOffset + (ulong)i * (ulong)programHeaderEntrySize;
            if (entry > (ulong)raw.Length - 56)
            {
                warnings.Add($"program header table is cut: kept {i} of {programHeaderCount} entries");
                break;
            }
            int entryOffset = (int)entry;
            uint type = U32(raw, entryOffset), flags = U32(raw, entryOffset + 4);
            segments.Add(new Segment(
                SegmentTypeName(type), U64(raw, entryOffset + 16), U64(raw, entryOffset + 8),
                U64(raw, entryOffset + 32), U64(raw, entryOffset + 40), SegmentFlags(flags)));
        }
        return segments;
    }

    private static List<RawSection> ParseSectionHeaders(byte[] raw, ulong sectionHeaderOffset, int sectionHeaderEntrySize, int sectionHeaderCount, List<string> warnings)
    {
        var rawSections = new List<RawSection>();
        if (sectionHeaderOffset == 0) return rawSections;
        if (sectionHeaderEntrySize < 64) throw new InvalidDataException($"section header entry too small: {sectionHeaderEntrySize} bytes");
        if (sectionHeaderOffset > (ulong)raw.Length)
        {
            warnings.Add("section header table is past end of file");
            return rawSections;
        }
        ulong count = (ulong)sectionHeaderCount;
        if (count == 0) count = U64(raw, Checked(sectionHeaderOffset, 64, raw.Length) + 32);
        if (count > 65_536) throw new InvalidDataException($"implausible section count: {count}");
        int trimmed = 0;
        for (ulong i = 0; i < count; i++)
        {
            ulong entry = sectionHeaderOffset + i * (ulong)sectionHeaderEntrySize;
            if (entry > (ulong)raw.Length - 64)
            {
                warnings.Add($"section header table is cut: kept {i} of {count} entries");
                break;
            }
            int entryOffset = (int)entry;
            var rawSection = new RawSection(
                NameOff: U32(raw, entryOffset), Type: U32(raw, entryOffset + 4), Flags: U64(raw, entryOffset + 8),
                Addr: U64(raw, entryOffset + 16), Offset: U64(raw, entryOffset + 24), Size: U64(raw, entryOffset + 32),
                Link: U32(raw, entryOffset + 40), Info: U32(raw, entryOffset + 44));
            if (rawSection.Type != SHT_NOBITS && rawSection.Size > 0 &&
                (rawSection.Offset > (ulong)raw.Length || rawSection.Size > (ulong)raw.Length - rawSection.Offset))
            {
                trimmed++;
                rawSection = rawSection with { Size = rawSection.Offset > (ulong)raw.Length ? 0 : (ulong)raw.Length - rawSection.Offset };
            }
            rawSections.Add(rawSection);
        }
        if (trimmed > 0) warnings.Add($"{trimmed} section(s) run past end of file and were trimmed");
        return rawSections;
    }

    private static List<Section> ReadSections(byte[] raw, List<RawSection> rawSections, int sectionNameIndex)
    {
        var sections = new List<Section>();
        RawSection? stringTableSection = sectionNameIndex < rawSections.Count ? rawSections[sectionNameIndex] : null;
        foreach (var rawSection in rawSections)
        {
            string name = stringTableSection is { } stringTable ? ReadCString(raw, stringTable.Offset + rawSection.NameOff, stringTable.Offset + stringTable.Size) : "";
            sections.Add(new Section(name, rawSection.Addr, rawSection.Offset, rawSection.Size, SectionTypeName(rawSection.Type), SectionFlags(rawSection.Flags)));
        }
        return sections;
    }

    internal static void AddMissingSections(byte[] raw, List<Section> sections, List<Segment> segments)
    {
        static string SegFlags(Segment segment) => "A" + (segment.Flags.Contains('W') ? "W" : "") + (segment.Flags.Contains('X') ? "X" : "");

        if (!sections.Any(s => s.IsExec && s.IsAlloc && s.HasFileData && s.Size > 0))
        {
            int count = 0;
            foreach (var executableSegment in segments.Where(s => s.Type == "LOAD" && s.Flags.Contains('X') && s.FileSize > 0))
            {
                string name = count == 0 ? ".text" : $".text.{count}";
                sections.Add(new Section(name, executableSegment.Addr, executableSegment.Offset, executableSegment.FileSize, "PROGBITS", SegFlags(executableSegment)));
                count++;
            }
        }
        var known = sections.Where(s => s.IsAlloc && !s.IsExec && s.HasFileData && s.Size > 0).OrderBy(s => s.Addr).ToList();
        int added = 0;
        foreach (var dataSegment in segments.Where(s => s.Type == "LOAD" && !s.Flags.Contains('X') && s.FileSize > 0))
        {
            var gaps = Gaps(dataSegment, known);
            if (gaps.Sum(gap => (double)gap.Size) < dataSegment.FileSize / 2.0) continue;
            foreach (var (address, size) in gaps)
            {
                ulong offset = dataSegment.Offset + (address - dataSegment.Addr);
                if (offset >= (ulong)raw.Length) continue;
                bool encrypted = EncryptedData.Looks(raw.AsSpan((int)offset, (int)Math.Min(size, (ulong)raw.Length - offset)));
                string name = (encrypted ? EncryptedData.SectionName : ".data") + (added == 0 ? "" : $".{added}");
                sections.Add(new Section(name, address, offset, size, "PROGBITS", SegFlags(dataSegment)));
                added++;
            }
        }
        if (!sections.Any(s => s.Name == ".eh_frame") && segments.FirstOrDefault(s => s.Type == "GNU_EH_FRAME") is { FileSize: > 0 } headerSegment)
        {
            if (!sections.Any(s => s.Name == ".eh_frame_hdr"))
                sections.Add(new Section(".eh_frame_hdr", headerSegment.Addr, headerSegment.Offset, headerSegment.FileSize, "PROGBITS", "A"));
            if (EhFrameFromHeader(raw, headerSegment, segments) is { } ehFrame) sections.Add(ehFrame);
        }
    }

    private static Section? EhFrameFromHeader(byte[] raw, Segment header, List<Segment> segments)
    {
        if (header.FileSize < 8 || header.Offset > (ulong)raw.Length - 8 || raw[(int)header.Offset] != 1) return null;
        byte encoding = raw[(int)header.Offset + 1];
        int field = (int)header.Offset + 4;
        long? pointer = (encoding & 0x0F) switch
        {
            0x03 => U32(raw, field),
            0x0B => (int)U32(raw, field),
            0x04 or 0x0C when field + 8 <= raw.Length => (long)U64(raw, field),
            _ => null,
        };
        if (pointer is null || (encoding & 0x70) is not (0x00 or 0x10)) return null;
        ulong address = unchecked((ulong)pointer.Value + ((encoding & 0x70) == 0x10 ? header.Addr + 4 : 0));
        var segment = segments.FirstOrDefault(s => s.Type == "LOAD" && address >= s.Addr && address < s.Addr + s.FileSize);
        if (segment is null) return null;
        ulong end = segment.Addr + segment.FileSize, offset = segment.Offset + (address - segment.Addr);
        if (header.Addr > address && header.Addr < end) end = header.Addr;
        if (offset >= (ulong)raw.Length) return null;
        return new Section(".eh_frame", address, offset, Math.Min(end - address, (ulong)raw.Length - offset), "PROGBITS", "A");
    }

    private static List<(ulong Addr, ulong Size)> Gaps(Segment segment, List<Section> known)
    {
        var gaps = new List<(ulong Addr, ulong Size)>();
        ulong position = segment.Addr, end = segment.Addr + segment.FileSize;
        foreach (var section in known)
        {
            if (section.Addr >= end || section.Addr + section.Size <= position) continue;
            if (section.Addr > position) gaps.Add((position, section.Addr - position));
            position = Math.Min(end, section.Addr + section.Size);
        }
        if (position < end) gaps.Add((position, end - position));
        return gaps;
    }

    private static List<RawSym> ReadDynamicSymbols(byte[] raw, List<RawSection> rawSections, List<Segment> segments, DynamicInfo? dynamicInfo)
    {
        var dynamicSymbols = new List<RawSym>();
        foreach (var rawSection in rawSections)
        {
            if (rawSection.Type != SHT_DYNSYM || rawSection.Link >= rawSections.Count) continue;
            dynamicSymbols = ReadSymbols(raw, rawSection.Offset, rawSection.Size / 24, rawSections[(int)rawSection.Link].Offset, rawSections[(int)rawSection.Link].Size);
            break;
        }
        if (dynamicSymbols.Count == 0 && dynamicInfo is { } dynamicData && dynamicData.SymTabVaddr != 0 && dynamicData.StrTabVaddr != 0 &&
            VaddrToFileOffset(segments, dynamicData.SymTabVaddr) is { } symbolOffset && VaddrToFileOffset(segments, dynamicData.StrTabVaddr) is { } stringTableOffset)
        {
            ulong symbolCount = SymbolCountFromHash(raw, segments, dynamicData);
            if (symbolCount > 0) dynamicSymbols = ReadSymbols(raw, symbolOffset, symbolCount, stringTableOffset, dynamicData.StrTabSize);
        }
        return dynamicSymbols;
    }

    private static (Dictionary<ushort, string> Libraries, ushort[] Versym) ReadVersionInfo(byte[] raw, List<RawSection> rawSections)
    {
        var libraryByVersion = new Dictionary<ushort, string>();
        ushort[] versionSymbols = Array.Empty<ushort>();
        foreach (var rawSection in rawSections)
        {
            if (rawSection.Type == SHT_GNU_VERSYM)
            {
                int count = (int)Math.Min(rawSection.Size / 2, (ulong)MaxSymbols);
                versionSymbols = new ushort[count];
                for (int i = 0; i < count; i++) versionSymbols[i] = U16(raw, Checked(rawSection.Offset + (ulong)i * 2, 2, raw.Length));
            }
            else if (rawSection.Type == SHT_GNU_VERNEED && rawSection.Link < rawSections.Count)
            {
                ReadVerNeeds(raw, rawSection, rawSections[(int)rawSection.Link], libraryByVersion);
            }
        }
        return (libraryByVersion, versionSymbols);
    }

    private static (RelocationTable Relocations, Dictionary<ulong, int> GotSlotToSym) ReadRelocations(
        byte[] raw, List<RawSection> rawSections, List<Segment> segments, DynamicInfo? dynamicInfo, List<RawSym> dynamicSymbols, List<string> warnings, ushort machine)
    {
        var gotSlotToSymbol = new Dictionary<ulong, int>();
        var relocationSlots = new List<ulong>();
        var relocationValues = new List<ulong>();
        void Table(string part, Action read) => Optional(warnings, part, 0, () => { read(); return 0; });

        bool sawRelaSection = false;
        foreach (var rawSection in rawSections)
        {
            if (rawSection.Type != SHT_RELA) continue;
            sawRelaSection = true;
            Table("relocation section", () => ProcessRelocations(raw, rawSection.Offset, rawSection.Size / 24, dynamicSymbols, relocationSlots, relocationValues, gotSlotToSymbol, machine));
        }
        if (!sawRelaSection && dynamicInfo is { } dynamicData)
        {
            if (dynamicData.RelaVaddr != 0 && VaddrToFileOffset(segments, dynamicData.RelaVaddr) is { } relocationOffset)
                Table("DT_RELA", () => ProcessRelocations(raw, relocationOffset, dynamicData.RelaSize / 24, dynamicSymbols, relocationSlots, relocationValues, gotSlotToSymbol, machine));
            if (dynamicData.JmpRelVaddr != 0 && VaddrToFileOffset(segments, dynamicData.JmpRelVaddr) is { } jumpRelocationOffset)
                Table("DT_JMPREL", () => ProcessRelocations(raw, jumpRelocationOffset, dynamicData.PltRelSize / 24, dynamicSymbols, relocationSlots, relocationValues, gotSlotToSymbol, machine));
        }
        if (dynamicInfo is { } packedData)
        {
            if (packedData.AndroidRelaVaddr != 0 && VaddrToFileOffset(segments, packedData.AndroidRelaVaddr) is { } packedOffset)
                Table("packed relocations", () => ProcessPackedRelocations(raw, packedOffset, packedData.AndroidRelaSize, dynamicSymbols, relocationSlots, relocationValues, gotSlotToSymbol, machine));
            if (packedData.RelrVaddr != 0 && VaddrToFileOffset(segments, packedData.RelrVaddr) is { } relrOffset)
                Table("RELR relocations", () => ProcessRelr(raw, segments, relrOffset, packedData.RelrSize, relocationSlots, relocationValues));
        }
        var relocations = relocationSlots.Count == 0 ? RelocationTable.Empty : new RelocationTable(relocationSlots.ToArray(), relocationValues.ToArray());
        return (relocations, gotSlotToSymbol);
    }

    internal static (List<Symbol> Imports, List<Symbol> Exports, List<Symbol> Defined, Dictionary<ulong, Symbol> GotSlots) BuildSymbols(
        List<RawSym> dynamicSymbols, ushort[] versionSymbols, Dictionary<ushort, string> versionLibrary, Dictionary<ulong, int> gotSlotToSymbol)
    {
        var gotBySymbol = new Dictionary<int, ulong>();
        foreach (var (slot, symbolIndex) in gotSlotToSymbol)
            if (!gotBySymbol.TryGetValue(symbolIndex, out var previousSlot) || slot < previousSlot) gotBySymbol[symbolIndex] = slot;

        var imports = new List<Symbol>();
        var exports = new List<Symbol>();
        var defined = new List<Symbol>();
        var importBySymbol = new Dictionary<int, Symbol>();
        var definedBySymbol = new Dictionary<int, Symbol>();
        for (int i = 1; i < dynamicSymbols.Count; i++)
        {
            var dynamicSymbol = dynamicSymbols[i];
            if (dynamicSymbol.Name.Length == 0 || dynamicSymbol.Type is 3 or 4) continue;
            if (dynamicSymbol.Shndx == 0)
            {
                string? library = null;
                if (i < versionSymbols.Length && versionLibrary.TryGetValue((ushort)(versionSymbols[i] & 0x7FFF), out var libraryName)) library = libraryName;
                var importSymbol = new Symbol(dynamicSymbol.Name, 0, 0, dynamicSymbol.Kind) { Library = library, GotAddr = gotBySymbol.GetValueOrDefault(i) };
                imports.Add(importSymbol);
                importBySymbol[i] = importSymbol;
            }
            else
            {
                var symbol = new Symbol(dynamicSymbol.Name, dynamicSymbol.Value, dynamicSymbol.Size, dynamicSymbol.Kind);
                defined.Add(symbol);
                definedBySymbol[i] = symbol;
                if (dynamicSymbol.Bind is 1 or 2) exports.Add(symbol);
            }
        }

        var gotSlots = new Dictionary<ulong, Symbol>();
        foreach (var (slot, slotSymbolIndex) in gotSlotToSymbol)
        {
            if (importBySymbol.TryGetValue(slotSymbolIndex, out var slotImport)) gotSlots[slot] = slotImport;
            else if (definedBySymbol.TryGetValue(slotSymbolIndex, out var target)) gotSlots[slot] = new Symbol(target.Name, target.Addr, target.Size, target.Kind);
        }
        return (imports, exports, defined, gotSlots);
    }

    private static void AddStaticSymbols(byte[] raw, List<RawSection> rawSections, List<Symbol> defined)
    {
        foreach (var rawSection in rawSections)
        {
            if (rawSection.Type != SHT_SYMTAB || rawSection.Link >= rawSections.Count) continue;
            var stringTable = rawSections[(int)rawSection.Link];
            foreach (var symbol in ReadSymbols(raw, rawSection.Offset, rawSection.Size / 24, stringTable.Offset, stringTable.Size).Skip(1))
            {
                if (symbol.Name.Length == 0 || symbol.Shndx == 0 || symbol.Type is 3 or 4) continue;
                defined.Add(new Symbol(symbol.Name, symbol.Value, symbol.Size, symbol.Kind));
            }
        }
    }

    private static (List<string> Libraries, string? SoName) ReadLibraries(byte[] raw, List<RawSection> rawSections, List<Segment> segments, DynamicInfo? dynamicInfo)
    {
        var libraries = new List<string>();
        string? soname = null;
        bool sawDynamicSection = false;
        foreach (var rawSection in rawSections)
        {
            if (rawSection.Type != SHT_DYNAMIC || rawSection.Link >= rawSections.Count) continue;
            sawDynamicSection = true;
            var stringTable = rawSections[(int)rawSection.Link];
            for (ulong i = 0; i < rawSection.Size / 16; i++)
            {
                int entryOffset = Checked(rawSection.Offset + i * 16, 16, raw.Length);
                long tag = (long)U64(raw, entryOffset);
                ulong entryValue = U64(raw, entryOffset + 8);
                if (tag == 0) break;
                if (tag is DT_NEEDED or DT_SONAME)
                {
                    string libraryName = ReadCString(raw, stringTable.Offset + entryValue, stringTable.Offset + stringTable.Size);
                    if (tag == DT_NEEDED) libraries.Add(libraryName); else soname = libraryName;
                }
            }
        }
        if (!sawDynamicSection && dynamicInfo is { } dynamicData && dynamicData.StrTabVaddr != 0 && VaddrToFileOffset(segments, dynamicData.StrTabVaddr) is { } stringTableOffset)
        {
            foreach (ulong nameOffset in dynamicData.NeededOffsets) libraries.Add(ReadCString(raw, stringTableOffset + nameOffset, stringTableOffset + dynamicData.StrTabSize));
            if (dynamicData.SonameOffset is { } sonameOff) soname = ReadCString(raw, stringTableOffset + sonameOff, stringTableOffset + dynamicData.StrTabSize);
        }
        return (libraries, soname);
    }

    private readonly record struct RawSection(
        uint NameOff, uint Type, ulong Flags, ulong Addr, ulong Offset, ulong Size, uint Link, uint Info);

    internal readonly record struct RawSym(string Name, int Type, int Bind, ushort Shndx, ulong Value, ulong Size)
    {
        public SymbolKind Kind => Type switch { 2 or 10 => SymbolKind.Function, 1 => SymbolKind.Object, _ => SymbolKind.Other };
    }

    private static List<RawSym> ReadSymbols(byte[] raw, ulong symtabOffset, ulong count, ulong strtabOffset, ulong strtabSize)
    {
        if (count > MaxSymbols) throw new InvalidDataException($"implausible symbol count: {count}");
        if (symtabOffset > (ulong)raw.Length) return new List<RawSym>();
        count = Math.Min(count, ((ulong)raw.Length - symtabOffset) / 24);
        var symbols = new List<RawSym>((int)count);
        for (ulong i = 0; i < count; i++)
        {
            int entryOffset = Checked(symtabOffset + i * 24, 24, raw.Length);
            uint nameOffset = U32(raw, entryOffset);
            byte info = raw[entryOffset + 4];
            ushort sectionIndex = U16(raw, entryOffset + 6);
            string name = i == 0 ? "" : ReadCString(raw, strtabOffset + nameOffset, strtabOffset + strtabSize);
            symbols.Add(new RawSym(name, info & 0xF, info >> 4, sectionIndex, U64(raw, entryOffset + 8), U64(raw, entryOffset + 16)));
        }
        return symbols;
    }

    private readonly record struct DynamicInfo(
        ulong SymTabVaddr, ulong StrTabVaddr, ulong StrTabSize, ulong HashVaddr, ulong GnuHashVaddr,
        ulong RelaVaddr, ulong RelaSize, ulong JmpRelVaddr, ulong PltRelSize,
        ulong AndroidRelaVaddr, ulong AndroidRelaSize, ulong RelrVaddr, ulong RelrSize,
        List<ulong> NeededOffsets, ulong? SonameOffset);

    private static DynamicInfo? ParseDynamicSegment(byte[] raw, List<Segment> segments)
    {
        var dynamicSegment = segments.FirstOrDefault(s => s.Type == "DYNAMIC");
        if (dynamicSegment is null || dynamicSegment.FileSize == 0) return null;

        ulong symbolTable = 0, stringTable = 0, stringTableSize = 0, hash = 0, gnuHash = 0, relocationTable = 0, relocationSize = 0, jumpRelocations = 0, pltRelocationSize = 0;
        ulong androidRela = 0, androidRelaSize = 0, relr = 0, relrSize = 0;
        var neededOffsets = new List<ulong>();
        ulong? sonameOff = null;
        ulong count = dynamicSegment.FileSize / 16;
        if (count > 10_000) throw new InvalidDataException($"implausible .dynamic entry count: {count}");
        for (ulong i = 0; i < count; i++)
        {
            int entryOffset = Checked(dynamicSegment.Offset + i * 16, 16, raw.Length);
            long tag = (long)U64(raw, entryOffset);
            ulong entryValue = U64(raw, entryOffset + 8);
            if (tag == 0) break;
            switch (tag)
            {
                case DT_SYMTAB: symbolTable = entryValue; break;
                case DT_STRTAB: stringTable = entryValue; break;
                case DT_STRSZ: stringTableSize = entryValue; break;
                case DT_HASH: hash = entryValue; break;
                case DT_GNU_HASH: gnuHash = entryValue; break;
                case DT_RELA: relocationTable = entryValue; break;
                case DT_RELASZ: relocationSize = entryValue; break;
                case DT_JMPREL: jumpRelocations = entryValue; break;
                case DT_PLTRELSZ: pltRelocationSize = entryValue; break;
                case DT_ANDROID_RELA: androidRela = entryValue; break;
                case DT_ANDROID_RELASZ: androidRelaSize = entryValue; break;
                case DT_RELR or DT_ANDROID_RELR: relr = entryValue; break;
                case DT_RELRSZ or DT_ANDROID_RELRSZ: relrSize = entryValue; break;
                case DT_NEEDED: neededOffsets.Add(entryValue); break;
                case DT_SONAME: sonameOff = entryValue; break;
            }
        }
        return new DynamicInfo(symbolTable, stringTable, stringTableSize, hash, gnuHash, relocationTable, relocationSize, jumpRelocations, pltRelocationSize, androidRela, androidRelaSize, relr, relrSize, neededOffsets, sonameOff);
    }

    private static ulong? VaddrToFileOffset(List<Segment> segments, ulong vaddr)
    {
        foreach (var segment in segments)
            if (segment.Type == "LOAD" && vaddr >= segment.Addr && vaddr < segment.Addr + segment.FileSize)
                return segment.Offset + (vaddr - segment.Addr);
        return null;
    }

    private static ulong SymbolCountFromHash(byte[] raw, List<Segment> segments, DynamicInfo dynamicInfo)
    {
        if (dynamicInfo.HashVaddr != 0 && VaddrToFileOffset(segments, dynamicInfo.HashVaddr) is { } hashOffset)
        {
            int tableOffset = Checked(hashOffset, 8, raw.Length);
            return U32(raw, tableOffset + 4);
        }
        if (dynamicInfo.GnuHashVaddr != 0 && VaddrToFileOffset(segments, dynamicInfo.GnuHashVaddr) is { } gnuHashOffset)
        {
            int gnuTableOffset = Checked(gnuHashOffset, 16, raw.Length);
            uint bucketCount = U32(raw, gnuTableOffset), symbolOffset = U32(raw, gnuTableOffset + 4), maskWordCount = U32(raw, gnuTableOffset + 8);
            ulong bucketsOffset = gnuHashOffset + 16 + (ulong)maskWordCount * 8;
            ulong chainOffset = bucketsOffset + (ulong)bucketCount * 4;
            uint maxIndex = 0;
            for (uint bucketIndex = 0; bucketIndex < bucketCount; bucketIndex++)
            {
                uint index = U32(raw, Checked(bucketsOffset + (ulong)bucketIndex * 4, 4, raw.Length));
                if (index > maxIndex) maxIndex = index;
            }
            if (maxIndex < symbolOffset) return symbolOffset;
            uint i = maxIndex;
            for (int guard = 0; guard < MaxSymbols; guard++, i++)
            {
                uint chainValue = U32(raw, Checked(chainOffset + (ulong)(i - symbolOffset) * 4, 4, raw.Length));
                if ((chainValue & 1) != 0) break;
            }
            return i + 1;
        }
        return 0;
    }

    private static void ProcessRelocations(byte[] raw, ulong offset, ulong count, List<RawSym> dynamicSymbols,
        List<ulong> relocationSlots, List<ulong> relocationValues, Dictionary<ulong, int> gotSlotToSymbol, ushort machine)
    {
        if (count > 20_000_000) throw new InvalidDataException($"implausible relocation count: {count}");
        for (ulong i = 0; i < count; i++)
        {
            int entryOffset = Checked(offset + i * 24, 24, raw.Length);
            AddRelocation(U64(raw, entryOffset), U64(raw, entryOffset + 8), U64(raw, entryOffset + 16), dynamicSymbols, relocationSlots, relocationValues, gotSlotToSymbol, machine);
        }
    }

    private static void AddRelocation(ulong slotOffset, ulong info, ulong addend, List<RawSym> dynamicSymbols,
        List<ulong> relocationSlots, List<ulong> relocationValues, Dictionary<ulong, int> gotSlotToSymbol, ushort machine)
    {
        uint type = NormalizeRelocationType(machine, (uint)(info & 0xFFFFFFFF));
        int symbolIndex = (int)(info >> 32);

        if (type == R_AARCH64_RELATIVE)
        {
            relocationSlots.Add(slotOffset);
            relocationValues.Add(addend);
        }
        else if (type is R_AARCH64_ABS64 or R_AARCH64_GLOB_DAT && symbolIndex > 0 && symbolIndex < dynamicSymbols.Count && dynamicSymbols[symbolIndex].Shndx != 0)
        {
            relocationSlots.Add(slotOffset);
            relocationValues.Add(dynamicSymbols[symbolIndex].Value + addend);
        }

        if (type is R_AARCH64_JUMP_SLOT or R_AARCH64_GLOB_DAT or R_AARCH64_ABS64
            && symbolIndex > 0 && symbolIndex < dynamicSymbols.Count && (dynamicSymbols[symbolIndex].Shndx == 0 || type == R_AARCH64_JUMP_SLOT))
            gotSlotToSymbol.TryAdd(slotOffset, symbolIndex);
    }

    private static uint NormalizeRelocationType(ushort machine, uint type) => machine != EM_X86_64 ? type : type switch
    {
        R_X86_64_64 => R_AARCH64_ABS64,
        R_X86_64_GLOB_DAT => R_AARCH64_GLOB_DAT,
        R_X86_64_JUMP_SLOT => R_AARCH64_JUMP_SLOT,
        R_X86_64_RELATIVE => R_AARCH64_RELATIVE,
        _ => type,
    };

    private static void ProcessPackedRelocations(byte[] raw, ulong offset, ulong size, List<RawSym> dynamicSymbols,
        List<ulong> relocationSlots, List<ulong> relocationValues, Dictionary<ulong, int> gotSlotToSymbol, ushort machine)
    {
        if (size < 4) return;
        int position = Checked(offset, 4, raw.Length);
        if (raw[position] != 'A' || raw[position + 1] != 'P' || raw[position + 2] != 'S' || raw[position + 3] != '2') return;
        position += 4;
        int end = (int)Math.Min(offset + size, (ulong)raw.Length);

        long count = ReadSleb(raw, ref position, end);
        if (count < 0 || count > 20_000_000) throw new InvalidDataException($"implausible relocation count: {count}");
        long slot = ReadSleb(raw, ref position, end), info = 0, addend = 0;

        for (long done = 0; done < count;)
        {
            long groupSize = ReadSleb(raw, ref position, end);
            long groupFlags = ReadSleb(raw, ref position, end);
            if (groupSize <= 0 || groupSize > count - done) throw new InvalidDataException($"bad relocation group size: {groupSize}");

            bool groupedByInfo = (groupFlags & 1) != 0, groupedByOffsetDelta = (groupFlags & 2) != 0;
            bool groupedByAddend = (groupFlags & 4) != 0, hasAddend = (groupFlags & 8) != 0;

            long groupOffsetDelta = groupedByOffsetDelta ? ReadSleb(raw, ref position, end) : 0;
            if (groupedByInfo) info = ReadSleb(raw, ref position, end);
            if (hasAddend && groupedByAddend) addend += ReadSleb(raw, ref position, end);
            else if (!hasAddend) addend = 0;

            for (long i = 0; i < groupSize; i++)
            {
                slot += groupedByOffsetDelta ? groupOffsetDelta : ReadSleb(raw, ref position, end);
                if (!groupedByInfo) info = ReadSleb(raw, ref position, end);
                if (hasAddend && !groupedByAddend) addend += ReadSleb(raw, ref position, end);
                AddRelocation((ulong)slot, (ulong)info, (ulong)addend, dynamicSymbols, relocationSlots, relocationValues, gotSlotToSymbol, machine);
            }
            done += groupSize;
        }
    }

    private static void ProcessRelr(byte[] raw, List<Segment> segments, ulong offset, ulong size, List<ulong> relocationSlots, List<ulong> relocationValues)
    {
        ulong count = size / 8;
        if (count > 20_000_000) throw new InvalidDataException($"implausible relocation count: {count}");
        ulong next = 0;
        for (ulong i = 0; i < count; i++)
        {
            ulong word = U64(raw, Checked(offset + i * 8, 8, raw.Length));
            if ((word & 1) == 0)
            {
                AddRelrSlot(raw, segments, word, relocationSlots, relocationValues);
                next = word + 8;
                continue;
            }
            ulong slot = next;
            for (word >>= 1; word != 0; word >>= 1, slot += 8)
                if ((word & 1) != 0) AddRelrSlot(raw, segments, slot, relocationSlots, relocationValues);
            next += 63 * 8;
        }
    }

    private static void AddRelrSlot(byte[] raw, List<Segment> segments, ulong slot, List<ulong> relocationSlots, List<ulong> relocationValues)
    {
        if (VaddrToFileOffset(segments, slot) is not { } slotOffset) return;
        relocationSlots.Add(slot);
        relocationValues.Add(U64(raw, Checked(slotOffset, 8, raw.Length)));
    }

    private static long ReadSleb(byte[] raw, ref int position, int end)
    {
        long result = 0;
        int shift = 0;
        byte value;
        do
        {
            if (position >= end) throw new InvalidDataException("packed relocations exceed section size");
            value = raw[position++];
            if (shift < 64) result |= (long)(value & 0x7F) << shift;
            shift += 7;
        } while ((value & 0x80) != 0);
        if (shift < 64 && (value & 0x40) != 0) result |= -1L << shift;
        return result;
    }

    private static void ReadVerNeeds(byte[] raw, RawSection versionNeed, RawSection stringTable, Dictionary<ushort, string> libraryByVersion)
    {
        ulong position = versionNeed.Offset;
        for (uint n = 0; n < versionNeed.Info && n < 4096; n++)
        {
            int entryOffset = Checked(position, 16, raw.Length);
            ushort auxCount = U16(raw, entryOffset + 2);
            string file = ReadCString(raw, stringTable.Offset + U32(raw, entryOffset + 4), stringTable.Offset + stringTable.Size);
            uint auxOffset = U32(raw, entryOffset + 8), next = U32(raw, entryOffset + 12);

            ulong auxPosition = position + auxOffset;
            for (int i = 0; i < auxCount; i++)
            {
                int auxiliary = Checked(auxPosition, 16, raw.Length);
                libraryByVersion[U16(raw, auxiliary + 6)] = file;
                uint auxNext = U32(raw, auxiliary + 12);
                if (auxNext == 0) break;
                auxPosition += auxNext;
            }
            if (next == 0) break;
            position += next;
        }
    }

    private static int Checked(ulong offset, int length, int total)
    {
        if (offset > (ulong)total || offset + (ulong)length > (ulong)total)
            throw new InvalidDataException($"structure at 0x{offset:X} exceeds file size");
        return (int)offset;
    }

    private static string ReadCString(byte[] raw, ulong start, ulong limit)
    {
        limit = Math.Min(limit, (ulong)raw.Length);
        if (start >= limit) return "";
        int begin = (int)start, end = begin, max = (int)limit;
        while (end < max && raw[end] != 0) end++;
        return Encoding.UTF8.GetString(raw, begin, end - begin);
    }

    private static ushort U16(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset));
    private static uint U32(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
    private static ulong U64(byte[] bytes, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(offset));

    internal static string SegmentTypeName(uint segmentType) => segmentType switch
    {
        0 => "NULL",
        1 => "LOAD",
        2 => "DYNAMIC",
        3 => "INTERP",
        4 => "NOTE",
        5 => "SHLIB",
        6 => "PHDR",
        7 => "TLS",
        0x6474e550 => "GNU_EH_FRAME",
        0x6474e551 => "GNU_STACK",
        0x6474e552 => "GNU_RELRO",
        0x6474e553 => "GNU_PROPERTY",
        0x70000001 => "ARM_EXIDX",
        _ => $"0x{segmentType:X}",
    };

    private static string SegmentFlags(uint flagBits) =>
        $"{((flagBits & 4) != 0 ? 'R' : '-')}{((flagBits & 2) != 0 ? 'W' : '-')}{((flagBits & 1) != 0 ? 'X' : '-')}";

    internal static string SectionTypeName(uint sectionType) => sectionType switch
    {
        0 => "NULL",
        1 => "PROGBITS",
        2 => "SYMTAB",
        3 => "STRTAB",
        4 => "RELA",
        5 => "HASH",
        6 => "DYNAMIC",
        7 => "NOTE",
        8 => "NOBITS",
        9 => "REL",
        11 => "DYNSYM",
        14 => "INIT_ARRAY",
        15 => "FINI_ARRAY",
        16 => "PREINIT_ARRAY",
        19 => "RELR",
        0x60000001 => "ANDROID_REL",
        0x60000002 => "ANDROID_RELA",
        0x6fffff00 => "ANDROID_RELR",
        0x6ffffff6 => "GNU_HASH",
        0x6ffffffd => "VERDEF",
        0x6ffffffe => "VERNEED",
        0x6fffffff => "VERSYM",
        _ => $"0x{sectionType:X}",
    };

    internal static string SectionFlags(ulong flagBits) =>
        ((flagBits & 2) != 0 ? "A" : "") + ((flagBits & 1) != 0 ? "W" : "") + ((flagBits & 4) != 0 ? "X" : "") + ((flagBits & 0x400) != 0 ? "T" : "");
}
