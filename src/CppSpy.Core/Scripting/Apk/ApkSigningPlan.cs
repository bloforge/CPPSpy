using System.Buffers.Binary;

namespace CppSpy.Core.Scripting.Apk;

internal sealed class ApkSigningPlan(long contentEnd, long offsetField, int offsetWidth, byte[] block)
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
        var field = rest.AsSpan((int)(offsetField - contentEnd), offsetWidth);
        if (offsetWidth == 8) BinaryPrimitives.WriteUInt64LittleEndian(field, (ulong)(contentEnd + block.Length));
        else BinaryPrimitives.WriteUInt32LittleEndian(field, (uint)(contentEnd + block.Length));
        output.Write(rest);
    }
}
