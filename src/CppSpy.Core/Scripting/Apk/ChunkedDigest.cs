using System.Security.Cryptography;

namespace CppSpy.Core.Scripting.Apk;

internal sealed class ChunkedDigest
{
    private const int ChunkSize = 1 << 20;
    private readonly List<byte[]> _digests = [];
    private readonly byte[] _chunk = new byte[ChunkSize];
    private int _filled;

    public void StartSection() => Flush();

    public void Write(ReadOnlySpan<byte> data)
    {
        while (!data.IsEmpty)
        {
            int take = Math.Min(ChunkSize - _filled, data.Length);
            data[..take].CopyTo(_chunk.AsSpan(_filled));
            _filled += take;
            data = data[take..];
            if (_filled == ChunkSize) Flush();
        }
    }

    public void WriteRange(Stream stream, long offset, long length)
    {
        var buffer = new byte[1 << 16];
        stream.Position = offset;
        for (long left = length; left > 0;)
        {
            int read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (read <= 0) throw new InvalidDataException("the package ends early");
            Write(buffer.AsSpan(0, read));
            left -= read;
        }
    }

    public byte[] Finish()
    {
        Flush();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData([0x5A]);
        hash.AppendData(SigningBytes.U32((uint)_digests.Count));
        foreach (var digest in _digests) hash.AppendData(digest);
        return hash.GetHashAndReset();
    }

    private void Flush()
    {
        if (_filled == 0) return;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData([0xA5]);
        hash.AppendData(SigningBytes.U32((uint)_filled));
        hash.AppendData(_chunk, 0, _filled);
        _digests.Add(hash.GetHashAndReset());
        _filled = 0;
    }
}
