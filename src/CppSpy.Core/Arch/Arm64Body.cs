using System.Buffers.Binary;
using System.Globalization;

namespace CppSpy.Core.Arch;

public static class Arm64Body
{
    private const uint Nop = 0xD503201F;

    public static string Listing(ReadOnlySpan<byte> code, ulong address)
    {
        var lines = new List<string>();
        for (int offset = 0; offset + 4 <= code.Length; offset += 4)
        {
            ReadOnlySpan<byte> word = code.Slice(offset, 4);
            lines.Add(Text(word, address + (ulong)offset) ?? $".inst 0x{BinaryPrimitives.ReadUInt32LittleEndian(word):X8}");
        }
        return string.Join('\n', lines);
    }

    public static Result<byte[]> Assemble(string text, ulong address)
    {
        var output = new List<byte>();
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            byte[] bytes;
            if (line.StartsWith(".inst ", StringComparison.Ordinal))
            {
                if (!TryParseWord(line, out uint word)) return Result<byte[]>.Fail($"bad word in '{line}', write .inst 0x followed by 8 hex digits");
                bytes = new byte[4];
                BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
            }
            else
            {
                var assembled = Arm64Assembler.Assemble(line, address + (ulong)output.Count);
                if (!assembled.IsOk) return Result<byte[]>.Fail(assembled.Error!);
                bytes = assembled.Value!;
            }
            output.AddRange(bytes);
        }
        return Result<byte[]>.Ok(output.ToArray());
    }

    public static byte[] Pad(byte[] code, int length)
    {
        var output = new byte[length];
        for (int offset = code.Length; offset + 4 <= length; offset += 4) BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset), Nop);
        code.CopyTo(output, 0);
        return output;
    }

    private static string? Text(ReadOnlySpan<byte> word, ulong pc)
    {
        var decoded = Arm64Disassembler.Disassemble(word, pc);
        if (decoded.Count != 1) return null;
        string text = $"{decoded[0].Mnemonic} {decoded[0].OpStr}".Trim();
        return Arm64Assembler.Assemble(text, pc) is { IsOk: true, Value: { } bytes } && bytes.AsSpan().SequenceEqual(word) ? text : null;
    }

    private static bool TryParseWord(string line, out uint word)
    {
        string value = line[6..].Trim();
        word = 0;
        return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
               uint.TryParse(value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out word);
    }
}
