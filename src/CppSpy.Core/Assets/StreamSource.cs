namespace CppSpy.Core.Assets;

public sealed record StreamSource(string Name, long Length, Func<long, int, Result<byte[]>> ReadRange)
{
    public static StreamSource FromBytes(string name, byte[] bytes) =>
        new(name, bytes.Length, (offset, count) => Result<byte[]>.Ok(bytes.AsSpan((int)offset, count).ToArray()));
}
