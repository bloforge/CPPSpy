using System.Buffers.Binary;

namespace CppSpy.Core.Il2Cpp;

public static partial class MetadataRecovery
{
    private const int T_UnresTypes = 26, T_UnresRanges = 27, T_WinrtNames = 28, T_WinrtStrings = 29, T_Exported = 30;
    private const int ImageSize = 40, AssemblySize = 64;
    private const uint SentinelToken = 0x20000000;

    private static void DeriveTail(byte[] metadataBytes, (int Off, int Size)[] tables, int imageCount, MetadataRecoveryReport report)
    {
        if (imageCount == 0) { MissingRange(report, T_FieldRefs, T_Exported); return; }
        byte[] d = metadataBytes;
        long length = d.Length;
        int imageStart = tables[T_Images].Off, assemblyStart = tables[T_Assemblies].Off;
        long assemblyEnd = assemblyStart + (long)imageCount * AssemblySize;
        if (assemblyEnd > length) { MissingRange(report, T_FieldRefs, T_Exported); return; }

        long exported = 0, customs = 0, references = 0;
        for (int i = 0; i < imageCount; i++)
        {
            long at = imageStart + (long)i * ImageSize;
            exported = Math.Max(exported, SpanEnd(I32(d, at + 16), U32(d, at + 20)));
            customs = Math.Max(customs, SpanEnd(I32(d, at + 32), U32(d, at + 36)));
        }
        for (int i = 0; i < imageCount; i++)
        {
            long at = assemblyStart + (long)i * AssemblySize;
            references = Math.Max(references, SpanEnd(I32(d, at + 8), U32(d, at + 12)));
        }

        long exportedStart = length - 4 * exported;
        if (exportedStart < assemblyEnd) { MissingRange(report, T_FieldRefs, T_Exported); return; }
        tables[T_Exported] = ((int)exportedStart, (int)(4 * exported));
        tables[T_WinrtNames] = ((int)exportedStart, 0);
        tables[T_WinrtStrings] = ((int)exportedStart, 0);

        long unresolvedStart = exportedStart, unresolvedTotal = 0;
        int unresolvedFound = 0;
        for (long at = exportedStart - 8; at >= assemblyEnd; at -= 8)
        {
            if (I32(d, at) != 0) continue;
            if (!RangesEnd(d, at, exportedStart, out long total)) continue;
            unresolvedStart = at;
            unresolvedTotal = total;
            unresolvedFound++;
        }
        if (unresolvedFound > 1) { MissingRange(report, T_FieldRefs, T_UnresRanges); return; }
        tables[T_UnresRanges] = ((int)unresolvedStart, (int)(exportedStart - unresolvedStart));

        long unresolvedTypesStart = unresolvedStart - 4 * unresolvedTotal;
        if (unresolvedTypesStart < assemblyEnd) { MissingRange(report, T_FieldRefs, T_UnresTypes); return; }
        tables[T_UnresTypes] = ((int)unresolvedTypesStart, (int)(4 * unresolvedTotal));

        long attributeStart = -1, attributeCount = 0;
        int attributeFound = 0;
        foreach (long count in new[] { customs, customs + 1 })
        {
            long at = unresolvedTypesStart - 8 * count;
            if (at < assemblyEnd || !AttributeRangesFit(d, imageStart, imageCount, at, count)) continue;
            attributeStart = at;
            attributeCount = count;
            attributeFound++;
        }
        if (attributeFound != 1) { MissingRange(report, T_FieldRefs, T_AttributeRanges); return; }
        tables[T_AttributeRanges] = ((int)attributeStart, (int)(8 * attributeCount));

        if (references == 0) { MissingRange(report, T_FieldRefs, T_AttributeData); return; }
        long referenceBytes = 4 * references, referenceStart = -1;
        int referenceFound = 0;
        for (long at = assemblyEnd; at <= attributeStart - referenceBytes && referenceFound < 2; at += 8)
        {
            if (!ReferencesFit(d, at, references, imageCount)) continue;
            referenceStart = at;
            referenceFound++;
        }
        if (referenceFound != 1) { MissingRange(report, T_FieldRefs, T_AttributeData); return; }
        tables[T_FieldRefs] = ((int)assemblyEnd, (int)(referenceStart - assemblyEnd));
        tables[T_RefAssemblies] = ((int)referenceStart, (int)referenceBytes);
        tables[T_AttributeData] = ((int)(referenceStart + referenceBytes), (int)(attributeStart - referenceStart - referenceBytes));

        report.Add($"tail tables located: {(referenceStart - assemblyEnd) / 8:N0} field references, {references:N0} referenced assemblies, " +
                   $"{attributeCount:N0} attribute ranges, {unresolvedTotal:N0} unresolved parameter types, {exported:N0} exported types");
    }

    private static bool AttributeRangesFit(byte[] d, int imageStart, int imageCount, long at, long count)
    {
        if (count > 0 && U32(d, at + 8 * (count - 1)) != SentinelToken) return false;
        if (count > 1 && U32(d, at + 4) != 0) return false;
        for (long k = 1; k < count; k++)
            if (U32(d, at + 8 * k + 4) < U32(d, at + 8 * (k - 1) + 4)) return false;
        for (int i = 0; i < imageCount; i++)
        {
            long image = imageStart + (long)i * ImageSize;
            long start = I32(d, image + 32), customs = U32(d, image + 36);
            if (customs == 0) continue;
            if (start < 0 || start + customs > count) return false;
            for (long j = start + 1; j < start + customs; j++)
                if (U32(d, at + 8 * j) <= U32(d, at + 8 * (j - 1))) return false;
        }
        return true;
    }

    private static bool ReferencesFit(byte[] d, long at, long count, int assemblyCount)
    {
        for (long k = 0; k < count; k++)
        {
            int value = I32(d, at + 4 * k);
            if (value < 0 || value >= assemblyCount) return false;
        }
        return true;
    }

    private static bool RangesEnd(byte[] d, long start, long end, out long total)
    {
        total = 0;
        if (start >= end || (end - start) % 8 != 0) return false;
        long expected = 0;
        for (long at = start; at < end; at += 8)
        {
            long first = I32(d, at), length = I32(d, at + 4);
            if (first != expected || length < 1) return false;
            expected = first + length;
        }
        total = expected;
        return true;
    }

    private static long SpanEnd(int start, uint count) => count == 0 || start < 0 ? 0 : start + (long)count;

    private static int I32(byte[] d, long at) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan((int)at));

    private static uint U32(byte[] d, long at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan((int)at));

    private static void MissingRange(MetadataRecoveryReport report, int first, int last)
    {
        for (int table = first; table <= last; table++) report.Missing.Add(TableNames[table]);
    }
}
