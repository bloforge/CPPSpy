using System.Runtime.InteropServices;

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
    public int GenericMethodTableStride { get; init; }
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
    private sealed record GenericTableCandidate(ulong Pointers, long PointerCount, ulong Invokers, long InvokerCount, int Stride);

    public static Result<Il2CppRegistration> Find(BinaryImage image, Il2CppMetadata metadata)
    {
        var reader = new PtrReader(image);
        var dataSections = image.Sections
            .Where(s => s.IsAlloc && !s.IsExec && s.HasFileData && s.Size >= 64 && s.Name is not (".eh_frame" or ".eh_frame_hdr" or ".gcc_except_table" or ".dynstr" or ".dynsym" or ".rodata"))
            .ToList();
        if (dataSections.Count == 0) return Result<Il2CppRegistration>.Fail("binary has no data sections to search");

        ulong typeDefCount = (ulong)metadata.Types.Length;
        bool tablesInMetadata = metadata.GenericMethodTable is not null;
        ulong typesAt = tablesInMetadata ? 32UL : 48, fieldOffsetsAt = tablesInMetadata ? 48UL : 80, typeSizesAt = tablesInMetadata ? 64UL : 96;
        ulong metaReg = 0;
        foreach (var section in dataSections)
        {
            ulong start = Align8(section.Addr);
            var slots = BitConverter.IsLittleEndian ? SectionSlots(image, start, section.Addr + section.Size) : default;
            for (ulong address = start; address + 0x80 <= section.Addr + section.Size; address += 8)
            {
                if (slots.Length > 0)
                {
                    int skip = slots[(int)((address - start + fieldOffsetsAt) / 8)..].IndexOf(typeDefCount);
                    if (skip < 0) break;
                    address += (ulong)skip * 8;
                    if (address + 0x80 > section.Addr + section.Size) break;
                }
                if (reader.U64(address + fieldOffsetsAt) != typeDefCount || reader.U64(address + typeSizesAt) != typeDefCount) continue;
                ulong typesCount = reader.U64(address + typesAt), typesPtr = reader.Ptr(address + typesAt + 8);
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
            ulong start = Align8(dataSection.Addr);
            var slots = BitConverter.IsLittleEndian ? SectionSlots(image, start, dataSection.Addr + dataSection.Size) : default;
            for (ulong slotAddress = start; slotAddress + 0x10 <= dataSection.Addr + dataSection.Size; slotAddress += 8)
            {
                if (slots.Length > 0)
                {
                    int skip = slots[(int)((slotAddress - start) / 8)..].IndexOfAnyInRange(1UL, (ulong)metadata.Images.Length + 8);
                    if (skip < 0) break;
                    slotAddress += (ulong)skip * 8;
                    if (slotAddress + 0x10 > dataSection.Addr + dataSection.Size) break;
                }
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
                if (found.Select(m => m.Name).Distinct(StringComparer.Ordinal).Count() != found.Count) continue;
                modulesCountAddr = slotAddress;
                modules = found;
                break;
            }
            if (modulesCountAddr != 0) break;
        }
        if (modulesCountAddr == 0)
            return Result<Il2CppRegistration>.Fail("code registration (per-assembly method tables) not found");

        ulong metadataRegistration = metaReg;
        long genericInstsCount = ReadCount(reader, metadataRegistration + 16);
        ulong genericInsts = reader.Ptr(metadataRegistration + 24);
        long genericMethodTableCount = tablesInMetadata ? 0 : ReadCount(reader, metadataRegistration + 32);
        ulong genericMethodTable = tablesInMetadata ? 0 : reader.Ptr(metadataRegistration + 40);
        long typesCountResult = ReadCount(reader, metadataRegistration + typesAt);
        ulong types = reader.Ptr(metadataRegistration + typesAt + 8);
        long methodSpecsCount = tablesInMetadata ? 0 : ReadCount(reader, metadataRegistration + 64);
        ulong methodSpecs = tablesInMetadata ? 0 : reader.Ptr(metadataRegistration + 72);
        long fieldOffsetsCount = ReadCount(reader, metadataRegistration + fieldOffsetsAt);
        ulong fieldOffsets = reader.Ptr(metadataRegistration + fieldOffsetsAt + 8);

        var genericCandidate = metadata.GenericMethodTable is { } entries
            ? FindGenericMethodPointers(reader, modulesCountAddr, entries)
            : FindGenericMethodPointers(reader, modulesCountAddr, genericMethodTable, genericMethodTableCount, methodSpecs, methodSpecsCount, metadata.Methods.Length)
              ?? LargestCodeArrays(reader, modulesCountAddr);

        var result = new Il2CppRegistration
        {
            MetadataRegistration = metadataRegistration,
            CodeRegistration = modulesCountAddr,
            GenericInstsCount = genericInstsCount,
            GenericInsts = genericInsts,
            GenericMethodTableCount = genericMethodTableCount,
            GenericMethodTable = genericMethodTable,
            GenericMethodTableStride = genericCandidate?.Stride ?? 0,
            TypesCount = typesCountResult,
            Types = types,
            MethodSpecsCount = methodSpecsCount,
            MethodSpecs = methodSpecs,
            FieldOffsetsCount = fieldOffsetsCount,
            FieldOffsets = fieldOffsets,
            MetadataUsagesCount = metadata.Version < 27 ? ReadCount(reader, metadataRegistration + 112) : 0,
            MetadataUsages = metadata.Version < 27 ? reader.Ptr(metadataRegistration + 120) : 0,
            GenericMethodPointers = genericCandidate?.Pointers ?? 0,
            GenericMethodPointersCount = genericCandidate?.PointerCount ?? 0,
            InvokerPointers = genericCandidate?.Invokers ?? 0,
            InvokerPointersCount = genericCandidate?.InvokerCount ?? 0,
            Modules = modules,
        };
        return Result<Il2CppRegistration>.Ok(result);
    }

    private static GenericTableCandidate? LargestCodeArrays(PtrReader reader, ulong modulesCountAddress)
    {
        var codeArrays = new List<(ulong Pointer, long Count)>();
        for (int back = 2; back <= 32; back++)
        {
            ulong pairAddress = modulesCountAddress - (ulong)back * 8;
            if (!reader.IsMapped(pairAddress, 16)) break;
            long pairCount = ReadCount(reader, pairAddress);
            ulong pointer = reader.Ptr(pairAddress + 8);
            if (pairCount < 16 || pairCount > 5_000_000 || !reader.IsMapped(pointer, 8)) continue;
            if (LooksLikeCodeArray(reader, pointer, pairCount)) codeArrays.Add((pointer, pairCount));
        }
        if (codeArrays.Count == 0) return null;
        codeArrays.Sort((x, y) => y.Count.CompareTo(x.Count));
        var invokers = codeArrays.Count > 1 ? codeArrays[1] : (Pointer: 0UL, Count: 0L);
        return new GenericTableCandidate(codeArrays[0].Pointer, codeArrays[0].Count, invokers.Pointer, invokers.Count, 0);
    }

    private static long ReadCount(PtrReader reader, ulong address)
    {
        ulong value = reader.U64(address);
        return value <= long.MaxValue ? (long)value : 0;
    }

    private static GenericTableCandidate? FindGenericMethodPointers(
        PtrReader reader,
        ulong modulesCountAddress,
        ulong genericMethodTable,
        long genericMethodTableCount,
        ulong methodSpecs,
        long methodSpecsCount,
        int methodDefinitionLimit)
    {
        if (genericMethodTableCount <= 0 || genericMethodTableCount > 10_000_000
            || methodSpecsCount <= 0 || methodSpecsCount > 10_000_000
            || !reader.IsMapped(genericMethodTable, 12)
            || !reader.IsMapped(methodSpecs, 12))
            return null;

        var matches = new List<GenericTableCandidate>();
        for (int back = 2; back <= 40; back++)
        {
            ulong distance = (ulong)back * 8;
            if (modulesCountAddress < distance) continue;
            ulong pairAddress = modulesCountAddress - distance;
            if (!reader.IsMapped(pairAddress, 16)) continue;

            long pointerCount = ReadCount(reader, pairAddress);
            ulong pointerArray = reader.Ptr(pairAddress + 8);
            if (pointerCount <= 0 || pointerCount > 5_000_000
                || !reader.IsMapped(pointerArray, checked((int)Math.Min(pointerCount * 8, int.MaxValue)))
                || !LooksLikeCodeArray(reader, pointerArray, pointerCount))
                continue;

            foreach (int stride in new[] { 12, 16 })
            {
                ulong invokerPair = pairAddress + (ulong)(stride == 12 ? 16 : 24);
                if (!reader.IsMapped(invokerPair, 16)) continue;
                long invokerCount = ReadCount(reader, invokerPair);
                ulong invokerArray = reader.Ptr(invokerPair + 8);
                if (invokerCount <= 0 || invokerCount > 5_000_000
                    || !reader.IsMapped(invokerArray, checked((int)Math.Min(invokerCount * 8, int.MaxValue)))
                    || !LooksLikeCodeArray(reader, invokerArray, invokerCount))
                    continue;

                if (!ValidGenericMethodTable(
                    reader, genericMethodTable, genericMethodTableCount,
                    methodSpecs, methodSpecsCount, pointerArray, pointerCount,
                    invokerArray, invokerCount, stride, methodDefinitionLimit))
                    continue;

                if (!matches.Any(m => m.Pointers == pointerArray && m.Invokers == invokerArray && m.Stride == stride))
                    matches.Add(new GenericTableCandidate(pointerArray, pointerCount, invokerArray, invokerCount, stride));
            }
        }

        return matches.Count == 1 ? matches[0] : null;
    }

    private static GenericTableCandidate? FindGenericMethodPointers(PtrReader reader, ulong modulesCountAddress, IReadOnlyList<GenericMethodEntry> entries)
    {
        if (entries.Count == 0) return null;
        long pointersNeeded = entries.Max(entry => entry.PointerIndex) + 1L, invokersNeeded = entries.Max(entry => entry.InvokerIndex) + 1L;
        var matches = new List<GenericTableCandidate>();
        for (int back = 2; back <= 40; back++)
        {
            ulong distance = (ulong)back * 8;
            if (modulesCountAddress < distance) continue;
            ulong pairAddress = modulesCountAddress - distance, invokerPair = pairAddress + 24;
            if (!reader.IsMapped(pairAddress, 16) || !reader.IsMapped(invokerPair, 16)) continue;
            long pointerCount = ReadCount(reader, pairAddress), invokerCount = ReadCount(reader, invokerPair);
            ulong pointerArray = reader.Ptr(pairAddress + 8), invokerArray = reader.Ptr(invokerPair + 8);
            if (pointerCount < pointersNeeded || pointerCount > 5_000_000 || invokerCount < invokersNeeded || invokerCount > 5_000_000) continue;
            if (!reader.IsMapped(pointerArray, (int)(pointerCount * 8)) || !reader.IsMapped(invokerArray, (int)(invokerCount * 8))) continue;
            if (!LooksLikeCodeArray(reader, pointerArray, pointerCount) || !LooksLikeCodeArray(reader, invokerArray, invokerCount)) continue;
            if (!ValidGenericMethodEntries(reader, entries, pointerArray, invokerArray)) continue;
            matches.Add(new GenericTableCandidate(pointerArray, pointerCount, invokerArray, invokerCount, 0));
        }
        return matches.Count == 1 ? matches[0] : null;
    }

    internal static bool ValidGenericMethodEntries(PtrReader reader, IReadOnlyList<GenericMethodEntry> entries, ulong pointers, ulong invokers)
    {
        foreach (var entry in entries)
        {
            if (entry.PointerIndex < 0) return false;
            ulong target = reader.Ptr(pointers + (ulong)entry.PointerIndex * 8);
            if (target != 0 && !reader.IsExecutable(target)) return false;
            if (entry.InvokerIndex < 0) continue;
            ulong invoker = reader.Ptr(invokers + (ulong)entry.InvokerIndex * 8);
            if (invoker != 0 && !reader.IsExecutable(invoker)) return false;
        }
        return true;
    }

    internal static bool ValidGenericMethodTable(
        PtrReader reader,
        ulong table,
        long tableCount,
        ulong methodSpecs,
        long methodSpecsCount,
        ulong genericPointers,
        long genericPointerCount,
        ulong invokers,
        long invokerCount,
        int stride,
        int methodDefinitionLimit)
    {
        if (tableCount > int.MaxValue / stride || !reader.IsMapped(table, checked((int)(tableCount * stride)))) return false;
        if (methodSpecsCount > int.MaxValue / 12 || !reader.IsMapped(methodSpecs, checked((int)(methodSpecsCount * 12)))) return false;

        for (long i = 0; i < tableCount; i++)
        {
            ulong entry = table + (ulong)i * (ulong)stride;
            int specIndex = reader.I32(entry);
            int pointerIndex = reader.I32(entry + 4);
            int invokerIndex = reader.I32(entry + 8);
            if (specIndex < 0 || specIndex >= methodSpecsCount
                || pointerIndex < 0 || pointerIndex >= genericPointerCount
                || invokerIndex < -1 || invokerIndex >= invokerCount)
                return false;

            ulong pointerSlot = genericPointers + (ulong)pointerIndex * 8;
            ulong target = reader.Ptr(pointerSlot);
            if (target != 0 && !reader.IsExecutable(target)) return false;

            if (invokerIndex >= 0)
            {
                ulong invokerTarget = reader.Ptr(invokers + (ulong)invokerIndex * 8);
                if (invokerTarget == 0 || !reader.IsExecutable(invokerTarget)) return false;
            }

            ulong spec = methodSpecs + (ulong)specIndex * 12;
            int methodDefinitionIndex = reader.I32(spec);
            if (methodDefinitionIndex < 0 || methodDefinitionIndex >= methodDefinitionLimit) return false;
            if (stride == 16 && reader.I32(entry + 12) < -1) return false;
        }

        return true;
    }

    private static ulong Align8(ulong address) => (address + 7) & ~7UL;

    private static ReadOnlySpan<ulong> SectionSlots(BinaryImage image, ulong start, ulong end)
    {
        if (end <= start || image.VaddrToOffset(start) is not { } offset || image.VaddrToOffset(end - 1) != offset + (end - 1 - start)) return default;
        if (offset + (end - start) > (ulong)image.Raw.Length) return default;
        return MemoryMarshal.Cast<byte, ulong>(image.Raw.AsSpan((int)offset, (int)(end - start)));
    }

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

        uint methodPointerCount = reader.U32(modAddr + 8);
        ulong methodPointers = reader.Ptr(modAddr + 16);
        if (methodPointerCount > 10_000_000) return false;
        if (methodPointerCount > 0 && !HoldsTable(reader, methodPointers, (ulong)methodPointerCount * 8)) return false;

        module = new CodeGenModule(name, modAddr, methodPointerCount, methodPointers);
        return true;
    }

    internal static bool HoldsTable(PtrReader reader, ulong address, ulong length) =>
        reader.IsMapped(address, (int)Math.Min(length, int.MaxValue)) ||
        reader.Image.Sections.Any(section => section.IsAlloc && !section.HasFileData && address >= section.Addr && length <= section.Size && address - section.Addr <= section.Size - length);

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
        return checkedCount > 0 && code * 10 >= checkedCount * 9;
    }
}
