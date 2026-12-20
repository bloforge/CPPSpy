using System.Buffers.Binary;

namespace CppSpy.Core.Scripting.Apk;

internal sealed class ApkSigningPlan(long contentEnd, long endOffset, byte[] block)
{
    public void WriteTo(string signablePath, Stream output)
    {
        using var file = File.OpenRead(signablePath);
        var buffer = new byte[1 << 20];
        for (long left = contentEnd; left > 0;)
        {
            int read = file.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (read <= 0) throw new InvalidDataException("the package ends early");
            output.Write(buffer, 0, read);
            left -= read;
        }
        output.Write(block);
        var rest = new byte[file.Length - contentEnd];
        file.Position = contentEnd;
        file.ReadExactly(rest);
        BinaryPrimitives.WriteUInt32LittleEndian(rest.AsSpan((int)(endOffset - contentEnd + 16)), (uint)(contentEnd + block.Length));
        output.Write(rest);
    }
}
