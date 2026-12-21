using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CppSpy.Core.Assets;

public static class ApkRewriter
{
    private const uint LocalSignature = 0x04034B50;
    private const uint CentralSignature = 0x02014B50;
    private const uint EndSignature = 0x06054B50;
    private const int LocalHeaderSize = 30;
    private const int CentralHeaderSize = 46;
    private const int EndHeaderSize = 22;
    private const int MaxCommentBytes = 65535;
    private const int MaxDirectoryBytes = 256 << 20;
    private const int CopyBuffer = 1 << 20;
    private const ushort Stored = 0;
    private const ushort Deflated = 8;
    private const ushort VersionNeeded = 20;
    private const ushort EncryptedFlag = 0x01;
    private const ushort DataDescriptorFlag = 0x08;
    private const ushort AlignmentExtraId = 0xD935;
    private const int WordAlignment = 4;
    private const int LibraryAlignment = 16384;

    private sealed record Entry(string Name, byte[] NameBytes, ushort VersionMade, ushort Flags, ushort Method, ushort Time, ushort Date, uint Crc, long Compressed, long Size, ushort InternalAttributes, uint ExternalAttributes, long DataOffset);

    private sealed record Replacement(string Path, long Size, uint Crc, ushort Method, long Compressed);

    private static readonly uint[] CrcTable = BuildCrcTable();

    public static Result<long> Write(string sourcePath, string outputPath, IReadOnlyDictionary<string, string> replacements, CancellationToken token = default, bool keepCompression = false, IReadOnlyList<(string Name, byte[] Data, ushort Time, ushort Date)>? leading = null, bool forceZip64 = false)
    {
        if (Path.GetFullPath(sourcePath) == Path.GetFullPath(outputPath)) return Result<long>.Fail("the new package must be a different file");
        var packed = new List<string>();
        try
        {
            using var source = File.OpenHandle(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var directory = ReadDirectory(source, RandomAccess.GetLength(source));
            if (!directory.IsOk) return Result<long>.Fail(directory.Error!);
            var entries = directory.Value!;
            foreach (string name in replacements.Keys)
                if (!entries.Any(entry => entry.Name == name)) return Result<long>.Fail($"{name} is not a file in the package");
            var prepared = new Dictionary<string, Replacement>(StringComparer.Ordinal);
            foreach (var (name, path) in replacements)
            {
                bool deflate = keepCompression && entries.First(entry => entry.Name == name).Method == Deflated;
                var replacement = Prepare(path, deflate, packed);
                if (!replacement.IsOk) return Result<long>.Fail(replacement.Error!);
                prepared[name] = replacement.Value!;
            }
            Result<long> written;
            using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                written = WriteArchive(source, output, entries, prepared, leading ?? [], token, forceZip64);
            if (!written.IsOk) DeleteQuietly(outputPath);
            return written;
        }
        catch (OperationCanceledException)
        {
            DeleteQuietly(outputPath);
            return Result<long>.Fail("cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<long>.Fail($"cannot write the package: {exception.Message}");
        }
        finally
        {
            foreach (string file in packed) DeleteQuietly(file);
        }
    }

    private static Result<Replacement> Prepare(string path, bool deflate, List<string> packed)
    {
        var measured = Measure(path);
        if (!measured.IsOk) return Result<Replacement>.Fail(measured.Error!);
        var (size, crc) = measured.Value;
        if (!deflate) return Result<Replacement>.Ok(new Replacement(path, size, crc, Stored, size));
        string temp = Path.GetTempFileName();
        packed.Add(temp);
        using (var input = File.OpenRead(path))
        using (var output = File.Create(temp))
        using (var deflater = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            input.CopyTo(deflater);
        return Result<Replacement>.Ok(new Replacement(temp, size, crc, Deflated, new FileInfo(temp).Length));
    }

    private static Result<long> WriteArchive(SafeFileHandle source, FileStream output, List<Entry> entries, IReadOnlyDictionary<string, Replacement> replacements, IReadOnlyList<(string Name, byte[] Data, ushort Time, ushort Date)> leading, CancellationToken token, bool forceZip64)
    {
        var directory = new MemoryStream();
        long written = 0;
        long count = 0;
        var buffer = new byte[CopyBuffer];
        foreach (var (name, data, time, date) in leading)
        {
            token.ThrowIfCancellationRequested();
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            uint crc = Crc(data);
            long localOffset = written;
            var local = LocalHeader(written, nameBytes, 0, Stored, time, date, crc, data.Length, data.Length, stored: true, name.EndsWith(".so", StringComparison.OrdinalIgnoreCase), forceZip64);
            output.Write(local.Header);
            output.Write(nameBytes);
            output.Write(local.Extra);
            output.Write(data);
            written += LocalHeaderSize + nameBytes.Length + local.Extra.Length + data.Length;
            var leadingEntry = new Entry(name, nameBytes, VersionNeeded, 0, Stored, time, date, crc, data.Length, data.Length, 0, 0, localOffset + LocalHeaderSize + nameBytes.Length + local.Extra.Length);
            WriteCentral(directory, leadingEntry, 0, Stored, crc, data.Length, data.Length, localOffset, forceZip64);
            count++;
        }
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (IsSignatureFile(entry.Name)) continue;
            if ((entry.Flags & EncryptedFlag) != 0) return Result<long>.Fail($"{entry.Name} is encrypted and cannot be copied");
            bool replaced = replacements.TryGetValue(entry.Name, out var replacement);
            ushort method = replaced ? replacement!.Method : entry.Method;
            long size = replaced ? replacement!.Size : entry.Size;
            uint crc = replaced ? replacement!.Crc : entry.Crc;
            long compressed = replaced ? replacement!.Compressed : entry.Compressed;
            ushort flags = (ushort)(entry.Flags & ~DataDescriptorFlag);
            var local = LocalHeader(written, entry.NameBytes, flags, method, entry.Time, entry.Date, crc, compressed, size, method == Stored, entry.Name.EndsWith(".so", StringComparison.OrdinalIgnoreCase), forceZip64);

            long localOffset = written;
            output.Write(local.Header);
            output.Write(entry.NameBytes);
            output.Write(local.Extra);
            written += LocalHeaderSize + entry.NameBytes.Length + local.Extra.Length;

            if (replaced)
            {
                using var file = File.OpenRead(replacement!.Path);
                for (int read; (read = file.Read(buffer)) > 0;)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, read);
                }
                written += compressed;
            }
            else
            {
                if (!CopyRange(source, entry.DataOffset, compressed, output, buffer, token)) return Result<long>.Fail($"{entry.Name} is cut short in the package");
                written += compressed;
            }

            WriteCentral(directory, entry, flags, method, crc, compressed, size, localOffset, forceZip64);
            count++;
        }
        long directoryOffset = written;
        directory.Position = 0;
        directory.CopyTo(output);
        long directoryLength = directory.Length;
        bool zip64End = forceZip64 || count >= Zip64Layout.Sentinel16 || directoryOffset >= Zip64Layout.Sentinel32 || directoryLength >= Zip64Layout.Sentinel32;
        if (zip64End)
        {
            long recordOffset = directoryOffset + directoryLength;
            output.Write(Zip64Layout.Record(count, directoryLength, directoryOffset));
            output.Write(Zip64Layout.Locator(recordOffset));
        }
        var end = new byte[EndHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(end, EndSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(8), zip64End ? Zip64Layout.Sentinel16 : (ushort)count);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(10), zip64End ? Zip64Layout.Sentinel16 : (ushort)count);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(12), zip64End ? Zip64Layout.Sentinel32 : (uint)directoryLength);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(16), zip64End ? Zip64Layout.Sentinel32 : (uint)directoryOffset);
        output.Write(end);
        return Result<long>.Ok(output.Length);
    }

    private sealed record LocalParts(byte[] Header, byte[] Extra);

    private static LocalParts LocalHeader(long localOffset, byte[] nameBytes, ushort flags, ushort method, ushort time, ushort date, uint crc, long compressed, long size, bool stored, bool library, bool forceZip64)
    {
        bool big = forceZip64 || compressed >= Zip64Layout.Sentinel32 || size >= Zip64Layout.Sentinel32;
        byte[] zip64 = big ? Zip64Layout.Extra(size, compressed) : [];
        byte[] align = stored ? AlignmentExtra(localOffset + LocalHeaderSize + nameBytes.Length + zip64.Length, library) : [];
        byte[] extra = [.. zip64, .. align];
        var header = new byte[LocalHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, LocalSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), big ? Zip64Layout.VersionNeeded : VersionNeeded);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), method);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), time);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), date);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(14), crc);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(18), big ? Zip64Layout.Sentinel32 : (uint)compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(22), big ? Zip64Layout.Sentinel32 : (uint)size);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)nameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), (ushort)extra.Length);
        return new LocalParts(header, extra);
    }

    private static void WriteCentral(MemoryStream directory, Entry entry, ushort flags, ushort method, uint crc, long compressed, long size, long localOffset, bool forceZip64)
    {
        bool sizeBig = forceZip64 || size >= Zip64Layout.Sentinel32;
        bool compressedBig = forceZip64 || compressed >= Zip64Layout.Sentinel32;
        bool offsetBig = forceZip64 || localOffset >= Zip64Layout.Sentinel32;
        var values = new List<long>();
        if (sizeBig) values.Add(size);
        if (compressedBig) values.Add(compressed);
        if (offsetBig) values.Add(localOffset);
        byte[] extra = values.Count > 0 ? Zip64Layout.Extra([.. values]) : [];
        var header = new byte[CentralHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, CentralSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), entry.VersionMade);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), values.Count > 0 ? Zip64Layout.VersionNeeded : VersionNeeded);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), method);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), entry.Time);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), entry.Date);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), crc);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), compressedBig ? Zip64Layout.Sentinel32 : (uint)compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), sizeBig ? Zip64Layout.Sentinel32 : (uint)size);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), (ushort)entry.NameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(30), (ushort)extra.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(32), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(34), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(36), entry.InternalAttributes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(38), entry.ExternalAttributes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(42), offsetBig ? Zip64Layout.Sentinel32 : (uint)localOffset);
        directory.Write(header);
        directory.Write(entry.NameBytes);
        directory.Write(extra);
    }

    internal static byte[] AlignmentExtra(long dataStart, bool library)
    {
        int alignment = library ? LibraryAlignment : WordAlignment;
        int pad = (int)((alignment - dataStart % alignment) % alignment);
        if (pad == 0) return [];
        if (pad < 4) pad += alignment;
        var extra = new byte[pad];
        BinaryPrimitives.WriteUInt16LittleEndian(extra, AlignmentExtraId);
        BinaryPrimitives.WriteUInt16LittleEndian(extra.AsSpan(2), (ushort)(pad - 4));
        return extra;
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static bool IsSignatureFile(string name)
    {
        if (!name.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)) return false;
        string file = name["META-INF/".Length..];
        if (file.Contains('/')) return false;
        return file.Equals("MANIFEST.MF", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".SF", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".RSA", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".DSA", StringComparison.OrdinalIgnoreCase)
            || file.EndsWith(".EC", StringComparison.OrdinalIgnoreCase);
    }

    private static bool CopyRange(SafeFileHandle source, long offset, long count, FileStream output, byte[] buffer, CancellationToken token)
    {
        for (long done = 0; done < count;)
        {
            token.ThrowIfCancellationRequested();
            int take = (int)Math.Min(buffer.Length, count - done);
            int read = RandomAccess.Read(source, buffer.AsSpan(0, take), offset + done);
            if (read <= 0) return false;
            output.Write(buffer, 0, read);
            done += read;
        }
        return true;
    }

    private static Result<(long Size, uint Crc)> Measure(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            uint crc = 0xFFFFFFFF;
            var buffer = new byte[CopyBuffer];
            for (int read; (read = file.Read(buffer)) > 0;)
                for (int i = 0; i < read; i++) crc = CrcTable[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
            return Result<(long, uint)>.Ok((file.Length, ~crc));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<(long, uint)>.Fail($"cannot read {Path.GetFileName(path)}: {exception.Message}");
        }
    }

    private static Result<List<Entry>> ReadDirectory(SafeFileHandle source, long length)
    {
        if (length < EndHeaderSize) return Result<List<Entry>>.Fail("file is too small to be a package");
        int tailSize = (int)Math.Min(length, EndHeaderSize + MaxCommentBytes);
        var tail = ReadBytes(source, length - tailSize, tailSize);
        if (tail is null) return Result<List<Entry>>.Fail("cannot read the end of the package");
        int end = LastIndexOfSignature(tail);
        if (end < 0) return Result<List<Entry>>.Fail("file has no zip directory");
        ulong count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 10));
        ulong directorySize = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 12));
        ulong directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        if (end >= Zip64Layout.LocatorSize && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end - Zip64Layout.LocatorSize)) == Zip64Layout.LocatorSignature)
        {
            ulong recordOffset = BinaryPrimitives.ReadUInt64LittleEndian(tail.AsSpan(end - Zip64Layout.LocatorSize + Zip64Layout.LocatorRecordField));
            if (recordOffset > (ulong)length) return Result<List<Entry>>.Fail("zip64 directory is out of range");
            var record = ReadBytes(source, (long)recordOffset, Zip64Layout.RecordSize);
            if (record is null || !Zip64Layout.IsRecord(record)) return Result<List<Entry>>.Fail("zip64 directory is damaged");
            count = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(32));
            directorySize = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(40));
            directoryOffset = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(Zip64Layout.RecordOffsetField));
        }
        else if (count == Zip64Layout.Sentinel16 || directorySize == Zip64Layout.Sentinel32 || directoryOffset == Zip64Layout.Sentinel32)
            return Result<List<Entry>>.Fail("zip64 directory is missing its locator");
        if (directorySize > MaxDirectoryBytes || directoryOffset > (ulong)length || directoryOffset + directorySize > (ulong)length)
            return Result<List<Entry>>.Fail("zip directory is out of range");
        if (count > directorySize / CentralHeaderSize) return Result<List<Entry>>.Fail("zip directory is damaged");
        var directory = ReadBytes(source, (long)directoryOffset, (int)directorySize);
        if (directory is null) return Result<List<Entry>>.Fail("cannot read the zip directory");

        var entries = new List<Entry>((int)count);
        int at = 0;
        for (int index = 0; index < (int)count; index++)
        {
            if (at + CentralHeaderSize > directory.Length || BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(at)) != CentralSignature)
                return Result<List<Entry>>.Fail("zip directory is damaged");
            var span = directory.AsSpan(at);
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(span[28..]);
            int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(span[30..]);
            int commentLength = BinaryPrimitives.ReadUInt16LittleEndian(span[32..]);
            if (at + CentralHeaderSize + nameLength + extraLength + commentLength > directory.Length)
                return Result<List<Entry>>.Fail("zip directory is damaged");
            byte[] nameBytes = directory.AsSpan(at + CentralHeaderSize, nameLength).ToArray();
            long compressed = BinaryPrimitives.ReadUInt32LittleEndian(span[20..]);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(span[24..]);
            long localOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[42..]);
            bool sizeBig = size == Zip64Layout.Sentinel32, compressedBig = compressed == Zip64Layout.Sentinel32, offsetBig = localOffset == Zip64Layout.Sentinel32;
            if (sizeBig || compressedBig || offsetBig)
            {
                int wanted = (sizeBig ? 1 : 0) + (compressedBig ? 1 : 0) + (offsetBig ? 1 : 0);
                if (!Zip64Layout.TryExtraValues(directory.AsSpan(at + CentralHeaderSize + nameLength, extraLength), wanted, out var values))
                    return Result<List<Entry>>.Fail("zip directory is damaged");
                int next = 0;
                if (sizeBig) size = values[next++];
                if (compressedBig) compressed = values[next++];
                if (offsetBig) localOffset = values[next];
            }
            var local = ReadBytes(source, localOffset, LocalHeaderSize);
            if (local is null || BinaryPrimitives.ReadUInt32LittleEndian(local) != LocalSignature)
                return Result<List<Entry>>.Fail("a file header in the package is damaged");
            long dataOffset = localOffset + LocalHeaderSize + BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(26)) + BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(28));
            if (localOffset < 0 || size < 0 || compressed < 0 || dataOffset > length || compressed > length - dataOffset) return Result<List<Entry>>.Fail("a file in the package runs past the end");
            entries.Add(new Entry(
                Encoding.UTF8.GetString(nameBytes),
                nameBytes,
                BinaryPrimitives.ReadUInt16LittleEndian(span[4..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[8..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[10..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[12..]),
                BinaryPrimitives.ReadUInt16LittleEndian(span[14..]),
                BinaryPrimitives.ReadUInt32LittleEndian(span[16..]),
                compressed,
                size,
                BinaryPrimitives.ReadUInt16LittleEndian(span[36..]),
                BinaryPrimitives.ReadUInt32LittleEndian(span[38..]),
                dataOffset));
            at += CentralHeaderSize + nameLength + extraLength + commentLength;
        }
        return Result<List<Entry>>.Ok(entries);
    }

    private static int LastIndexOfSignature(byte[] tail)
    {
        for (int at = tail.Length - EndHeaderSize; at >= 0; at--)
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at)) == EndSignature) return at;
        return -1;
    }

    private static byte[]? ReadBytes(SafeFileHandle source, long offset, int count)
    {
        var buffer = new byte[count];
        for (int done = 0; done < count;)
        {
            int read = RandomAccess.Read(source, buffer.AsSpan(done), offset + done);
            if (read <= 0) return null;
            done += read;
        }
        return buffer;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte item in data) crc = CrcTable[(crc ^ item) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }
}
