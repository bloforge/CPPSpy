using System.Buffers.Binary;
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
    private const ushort VersionNeeded = 20;
    private const ushort EncryptedFlag = 0x01;
    private const ushort DataDescriptorFlag = 0x08;
    private const ushort AlignmentExtraId = 0xD935;
    private const int WordAlignment = 4;
    private const int LibraryAlignment = 16384;

    private sealed record Entry(string Name, byte[] NameBytes, ushort VersionMade, ushort Flags, ushort Method, ushort Time, ushort Date, uint Crc, long Compressed, long Size, ushort InternalAttributes, uint ExternalAttributes, long DataOffset);

    private static readonly uint[] CrcTable = BuildCrcTable();

    public static Result<long> Write(string sourcePath, string outputPath, IReadOnlyDictionary<string, string> replacements, CancellationToken token = default)
    {
        if (Path.GetFullPath(sourcePath) == Path.GetFullPath(outputPath)) return Result<long>.Fail("the new package must be a different file");
        try
        {
            using var source = File.OpenHandle(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            var directory = ReadDirectory(source, RandomAccess.GetLength(source));
            if (!directory.IsOk) return Result<long>.Fail(directory.Error!);
            var entries = directory.Value!;
            foreach (string name in replacements.Keys)
                if (!entries.Any(entry => entry.Name == name)) return Result<long>.Fail($"{name} is not a file in the package");
            var sizes = new Dictionary<string, (long Size, uint Crc)>(StringComparer.Ordinal);
            foreach (var (name, path) in replacements)
            {
                var measured = Measure(path);
                if (!measured.IsOk) return Result<long>.Fail(measured.Error!);
                sizes[name] = measured.Value;
            }
            Result<long> written;
            using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                written = WriteArchive(source, output, entries, replacements, sizes, token);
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
    }

    private static Result<long> WriteArchive(SafeFileHandle source, FileStream output, List<Entry> entries, IReadOnlyDictionary<string, string> replacements, Dictionary<string, (long Size, uint Crc)> sizes, CancellationToken token)
    {
        var directory = new MemoryStream();
        long written = 0;
        int count = 0;
        var buffer = new byte[CopyBuffer];
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (IsSignatureFile(entry.Name)) continue;
            if ((entry.Flags & EncryptedFlag) != 0) return Result<long>.Fail($"{entry.Name} is encrypted and cannot be copied");
            bool replaced = replacements.TryGetValue(entry.Name, out var path);
            ushort method = replaced ? Stored : entry.Method;
            long size = replaced ? sizes[entry.Name].Size : entry.Size;
            uint crc = replaced ? sizes[entry.Name].Crc : entry.Crc;
            long compressed = replaced ? size : entry.Compressed;
            if (compressed > uint.MaxValue || size > uint.MaxValue || written > uint.MaxValue) return Result<long>.Fail("the package is too large for the zip format");
            ushort flags = (ushort)(entry.Flags & ~DataDescriptorFlag);
            byte[] extra = method == Stored ? AlignmentExtra(written + LocalHeaderSize + entry.NameBytes.Length, entry.Name.EndsWith(".so", StringComparison.OrdinalIgnoreCase)) : [];

            var header = new byte[LocalHeaderSize];
            BinaryPrimitives.WriteUInt32LittleEndian(header, LocalSignature);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), VersionNeeded);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), flags);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), method);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), entry.Time);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), entry.Date);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(14), crc);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(18), (uint)compressed);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(22), (uint)size);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(26), (ushort)entry.NameBytes.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), (ushort)extra.Length);
            output.Write(header);
            output.Write(entry.NameBytes);
            output.Write(extra);
            long localOffset = written;
            written += LocalHeaderSize + entry.NameBytes.Length + extra.Length;

            if (replaced)
            {
                using var file = File.OpenRead(path!);
                for (int read; (read = file.Read(buffer)) > 0;)
                {
                    token.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, read);
                }
                written += size;
            }
            else
            {
                if (!CopyRange(source, entry.DataOffset, compressed, output, buffer, token)) return Result<long>.Fail($"{entry.Name} is cut short in the package");
                written += compressed;
            }

            WriteCentral(directory, entry, flags, method, crc, compressed, size, localOffset, extra);
            count++;
        }
        if (written + directory.Length > uint.MaxValue || count > ushort.MaxValue) return Result<long>.Fail("the package is too large for the zip format");
        uint directoryOffset = (uint)written;
        directory.Position = 0;
        directory.CopyTo(output);
        var end = new byte[EndHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(end, EndSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(8), (ushort)count);
        BinaryPrimitives.WriteUInt16LittleEndian(end.AsSpan(10), (ushort)count);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(12), (uint)directory.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(end.AsSpan(16), directoryOffset);
        output.Write(end);
        return Result<long>.Ok(output.Length);
    }

    private static void WriteCentral(MemoryStream directory, Entry entry, ushort flags, ushort method, uint crc, long compressed, long size, long localOffset, byte[] extra)
    {
        var header = new byte[CentralHeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, CentralSignature);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), entry.VersionMade);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), VersionNeeded);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8), flags);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10), method);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(12), entry.Time);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(14), entry.Date);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), crc);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), (uint)compressed);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), (uint)size);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(28), (ushort)entry.NameBytes.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(30), (ushort)extra.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(32), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(34), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(36), entry.InternalAttributes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(38), entry.ExternalAttributes);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(42), (uint)localOffset);
        directory.Write(header);
        directory.Write(entry.NameBytes);
        directory.Write(extra);
    }

    private static byte[] AlignmentExtra(long dataStart, bool library)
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
            if (file.Length > uint.MaxValue) return Result<(long, uint)>.Fail($"{Path.GetFileName(path)} is too large for the zip format");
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
        int count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 10));
        uint directorySize = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 12));
        uint directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        if (count == ushort.MaxValue || directorySize == uint.MaxValue || directoryOffset == uint.MaxValue)
            return Result<List<Entry>>.Fail("zip64 packages are not supported");
        if (directorySize > MaxDirectoryBytes || directoryOffset + (long)directorySize > length)
            return Result<List<Entry>>.Fail("zip directory is out of range");
        var directory = ReadBytes(source, directoryOffset, (int)directorySize);
        if (directory is null) return Result<List<Entry>>.Fail("cannot read the zip directory");

        var entries = new List<Entry>(count);
        int at = 0;
        for (int index = 0; index < count; index++)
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
            long localOffset = BinaryPrimitives.ReadUInt32LittleEndian(span[42..]);
            var local = ReadBytes(source, localOffset, LocalHeaderSize);
            if (local is null || BinaryPrimitives.ReadUInt32LittleEndian(local) != LocalSignature)
                return Result<List<Entry>>.Fail("a file header in the package is damaged");
            long dataOffset = localOffset + LocalHeaderSize + BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(26)) + BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(28));
            long compressed = BinaryPrimitives.ReadUInt32LittleEndian(span[20..]);
            if (dataOffset > length || compressed > length - dataOffset) return Result<List<Entry>>.Fail("a file in the package runs past the end");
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
                BinaryPrimitives.ReadUInt32LittleEndian(span[24..]),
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
}
