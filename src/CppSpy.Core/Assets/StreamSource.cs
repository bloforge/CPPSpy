namespace CppSpy.Core.Assets;

public sealed record StreamSource(string Name, long Length, Func<long, int, Result<byte[]>> ReadRange)
{
    internal static Result<byte[]> Read(IReadOnlyDictionary<string, StreamSource> streams, string path, long offset, long size, string what)
    {
        string name = Path.GetFileName(path);
        if (!streams.TryGetValue(name, out var source)) return Result<byte[]>.Fail($"stream {name} is not in the loaded files");
        if (offset < 0 || size < 0 || size > Array.MaxLength || offset > source.Length - size) return Result<byte[]>.Fail($"{what} data is out of range of its stream");
        return source.ReadRange(offset, (int)size);
    }

    public static StreamSource FromBytes(string name, byte[] bytes) =>
        new(name, bytes.Length, (offset, count) => offset < 0 || count < 0 || offset > bytes.Length - count
            ? Result<byte[]>.Fail($"the range asked for is outside {name}")
            : Result<byte[]>.Ok(bytes.AsSpan((int)offset, count).ToArray()));

    public static StreamSource FromFile(string name, string path, long start, long length) =>
        new(name, length, (offset, count) =>
        {
            if (offset < 0 || count < 0 || offset > length - count) return Result<byte[]>.Fail($"the range asked for is outside {name}");
            try
            {
                using var handle = File.OpenHandle(path, options: FileOptions.RandomAccess);
                var buffer = new byte[count];
                for (int done = 0; done < count;)
                {
                    int read = RandomAccess.Read(handle, buffer.AsSpan(done), start + offset + done);
                    if (read <= 0) return Result<byte[]>.Fail($"{name} ended early");
                    done += read;
                }
                return Result<byte[]>.Ok(buffer);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<byte[]>.Fail($"cannot read {name}: {exception.Message}");
            }
        });
}
