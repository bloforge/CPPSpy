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
        new(name, bytes.Length, (offset, count) => Result<byte[]>.Ok(bytes.AsSpan((int)offset, count).ToArray()));
}
