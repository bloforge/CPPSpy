namespace CppSpy.Core.Il2Cpp;

public sealed record CodeGenModule(string Name, ulong Address, uint MethodPointerCount, ulong MethodPointers);

public sealed class Il2CppRegistration
{
    public ulong MetadataRegistration { get; init; }
    public ulong CodeRegistration { get; init; }

    public long TypesCount { get; init; }
    public ulong Types { get; init; }
    public long GenericInstsCount { get; init; }
    public ulong GenericInsts { get; init; }
    public long MethodSpecsCount { get; init; }
    public ulong MethodSpecs { get; init; }
    public long GenericMethodTableCount { get; init; }
    public ulong GenericMethodTable { get; init; }
    public ulong FieldOffsets { get; init; }
    public long FieldOffsetsCount { get; init; }
    public long MetadataUsagesCount { get; init; }
    public ulong MetadataUsages { get; init; }

    public long GenericMethodPointersCount { get; init; }
    public ulong GenericMethodPointers { get; init; }
    public long InvokerPointersCount { get; init; }
    public ulong InvokerPointers { get; init; }

    public required IReadOnlyList<CodeGenModule> Modules { get; init; }
}

public static class RegistrationFinder
{
    public static Result<Il2CppRegistration> Find(BinaryImage image, Il2CppMetadata metadata)
    {
        var reader = new PtrReader(image);
        var dataSections = image.Sections
            .Where(s => s.IsAlloc && !s.IsExec && s.HasFileData && s.Size >= 64 && s.Name is not (".eh_frame" or ".eh_frame_hdr" or ".gcc_except_table" or ".dynstr" or ".dynsym" or ".rodata"))
            .ToList();
        if (dataSections.Count == 0) return Result<Il2CppRegistration>.Fail("binary has no data sections to search");

        ulong typeDefCount = (ulong)metadata.Types.Length;
        ulong metaReg = 0;
        foreach (var section in dataSections)
        {
            for (ulong address = Align8(section.Addr); address + 0x80 <= section.Addr + section.Size; address += 8)
            {
                if (reader.U64(address + 80) != typeDefCount || reader.U64(address + 96) != typeDefCount) continue;
                ulong typesCount = reader.U64(address + 48), typesPtr = reader.Ptr(address + 56);
                if (typesCount < typeDefCount || typesCount > 5_000_000 || !reader.IsMapped(typesPtr, 8)) continue;
                if (!reader.IsMapped(reader.Ptr(typesPtr), 16)) continue;
                metaReg = address;
                break;
            }
            if (metaReg != 0) break;
        }
        if (metaReg == 0)
            return Result<Il2CppRegistration>.Fail("metadata registration not found; the binary may not match the metadata file (different build or unsupported Unity version)");

        var imageNames = metadata.Images.Select(i => metadata.GetString(i.NameIndex)).ToHashSet(StringComparer.Ordinal);
        ulong modulesCountAddr = 0;
        var modules = new List<CodeGenModule>();
        foreach (var dataSection in dataSections)
        {
            for (ulong slotAddress = Align8(dataSection.Addr); slotAddress + 0x10 <= dataSection.Addr + dataSection.Size; slotAddress += 8)
            {
                ulong count = reader.U64(slotAddress);
                if (count < 1 || count > (ulong)metadata.Images.Length + 8) continue;
                if (!reader.TryPtr(slotAddress + 8, out var array) || !reader.IsMapped(array, 8)) continue;
                if (!TryModule(reader, array, imageNames, out var first)) continue;

                var found = new List<CodeGenModule> { first };
                bool ok = true;
                for (ulong i = 1; i < count && ok; i++)
                {
                    if (!reader.TryPtr(array + i * 8, out var modulePointer) || !TryModuleAt(reader, modulePointer, imageNames, out var codeGenModule)) ok = false;
                    else found.Add(codeGenModule);
                }
                if (!ok) continue;
                modulesCountAddr = slotAddress;
                modules = found;
                break;
            }
            if (modulesCountAddr != 0) break;
        }
        if (modulesCountAddr == 0)
            return Result<Il2CppRegistration>.Fail("code registration (per-assembly method tables) not found");

        var codeArrays = new List<(ulong Ptr, long Count)>();
        for (int back = 2; back <= 32; back++)
        {
            ulong pairAddr = modulesCountAddr - (ulong)back * 8;
            if (!reader.IsMapped(pairAddr, 16)) break;
            ulong pairCount = reader.U64(pairAddr), pointer = reader.Ptr(pairAddr + 8);
            if (pairCount < 16 || pairCount > 5_000_000 || !reader.IsMapped(pointer, 8)) continue;
            if (LooksLikeCodeArray(reader, pointer, (long)pairCount)) codeArrays.Add((pointer, (long)pairCount));
        }
        codeArrays.Sort((x, y) => y.Count.CompareTo(x.Count));
        ulong genMethodPtrs = codeArrays.Count > 0 ? codeArrays[0].Ptr : 0, invokers = codeArrays.Count > 1 ? codeArrays[1].Ptr : 0;
        long genMethodPtrCount = codeArrays.Count > 0 ? codeArrays[0].Count : 0, invokerCount = codeArrays.Count > 1 ? codeArrays[1].Count : 0;
        ulong codeReg = modulesCountAddr;

        ulong metadataRegistration = metaReg;
        var result = new Il2CppRegistration
        {
            MetadataRegistration = metadataRegistration,
            CodeRegistration = codeReg,
            GenericInstsCount = (long)reader.U64(metadataRegistration + 16),
            GenericInsts = reader.Ptr(metadataRegistration + 24),
            GenericMethodTableCount = (long)reader.U64(metadataRegistration + 32),
            GenericMethodTable = reader.Ptr(metadataRegistration + 40),
            TypesCount = (long)reader.U64(metadataRegistration + 48),
            Types = reader.Ptr(metadataRegistration + 56),
            MethodSpecsCount = (long)reader.U64(metadataRegistration + 64),
            MethodSpecs = reader.Ptr(metadataRegistration + 72),
            FieldOffsetsCount = (long)reader.U64(metadataRegistration + 80),
            FieldOffsets = reader.Ptr(metadataRegistration + 88),
            MetadataUsagesCount = metadata.Version < 27 ? (long)reader.U64(metadataRegistration + 112) : 0,
            MetadataUsages = metadata.Version < 27 ? reader.Ptr(metadataRegistration + 120) : 0,
            GenericMethodPointers = genMethodPtrs,
            GenericMethodPointersCount = genMethodPtrCount,
            InvokerPointers = invokers,
            InvokerPointersCount = invokerCount,
            Modules = modules,
        };
        return Result<Il2CppRegistration>.Ok(result);
    }

    private static ulong Align8(ulong address) => (address + 7) & ~7UL;

    private static bool TryModule(PtrReader reader, ulong arrayAddr, HashSet<string> imageNames, out CodeGenModule module)
    {
        module = null!;
        return reader.TryPtr(arrayAddr, out var pointer) && TryModuleAt(reader, pointer, imageNames, out module);
    }

    private static bool TryModuleAt(PtrReader reader, ulong modAddr, HashSet<string> imageNames, out CodeGenModule module)
    {
        module = null!;
        if (!reader.IsMapped(modAddr, 24) || !reader.TryPtr(modAddr, out var namePtr)) return false;
        if (!reader.LooksLikeName(namePtr, out var name) || !imageNames.Contains(name)) return false;
        module = new CodeGenModule(name, modAddr, reader.U32(modAddr + 8), reader.Ptr(modAddr + 16));
        return true;
    }

    private static bool LooksLikeCodeArray(PtrReader reader, ulong array, long count)
    {
        int checkedCount = 0, code = 0;
        for (long i = 0; i < Math.Min(count, 64); i++)
        {
            ulong slot = array + (ulong)i * 8;
            if (!reader.IsMapped(slot, 8)) return false;
            ulong slotValue = reader.Ptr(slot);
            if (slotValue == 0) continue;
            checkedCount++;
            if (reader.IsExecutable(slotValue)) code++;
        }
        return checkedCount >= 4 && code * 10 >= checkedCount * 9;
    }
}
