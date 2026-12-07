using System.Buffers.Binary;
using Gee.External.Capstone;
using Gee.External.Capstone.Arm64;

namespace CppSpy.Core.Arch;

public static class Arm64Disassembler
{
    [ThreadStatic] private static CapstoneArm64Disassembler? _capstone;

    public static IReadOnlyList<Instruction> Disassemble(ReadOnlySpan<byte> code, ulong startAddress)
    {
        byte[] buffer = code.ToArray();
        var result = new List<Instruction>(buffer.Length / 4);
        var capstone = _capstone ??= CreateCapstone();

        int position = 0;
        while (position + 4 <= buffer.Length)
        {
            byte[] chunk = position == 0 ? buffer : buffer[position..];
            foreach (var instruction in capstone.Disassemble(chunk, (long)(startAddress + (ulong)position)))
            {
                result.Add(new Instruction((ulong)instruction.Address, instruction.Bytes, instruction.Mnemonic, instruction.Operand));
                position += instruction.Bytes.Length;
            }
            if (position + 4 > buffer.Length) break;

            uint word = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(position));
            result.Add(new Instruction(startAddress + (ulong)position, buffer[position..(position + 4)], ".word", $"0x{word:x8}"));
            position += 4;
        }

        for (; position < buffer.Length; position++)
            result.Add(new Instruction(startAddress + (ulong)position, new[] { buffer[position] }, ".byte", $"0x{buffer[position]:x2}"));
        return result;
    }

    private static CapstoneArm64Disassembler CreateCapstone()
    {
        var capstone = CapstoneDisassembler.CreateArm64Disassembler(Arm64DisassembleMode.Arm);
        capstone.EnableInstructionDetails = false;
        return capstone;
    }

    public static Result<IReadOnlyList<Instruction>> DisassembleRange(BinaryImage image, ulong address, int size)
    {
        if (ArchGate.Refusal(image, "disassembly") is { } refusal) return Result<IReadOnlyList<Instruction>>.Fail(refusal);
        if (image.ReadAt(address, size) is not { } memory)
            return Result<IReadOnlyList<Instruction>>.Fail($"address 0x{address:X} is not mapped in the file");
        return Result<IReadOnlyList<Instruction>>.Ok(Disassemble(memory.Span, address));
    }

    public static Result<IReadOnlyList<Instruction>> Disassemble(BinaryImage image, Function function)
    {
        if (function.Instructions.Count > 0)
            return Result<IReadOnlyList<Instruction>>.Ok(function.Instructions);
        var range = DisassembleRange(image, function.Addr, (int)Math.Min(function.Size, int.MaxValue));
        if (!range.IsOk) return range;
        function.Instructions.AddRange(range.Value!);
        foreach (var instruction in function.Instructions)
            if (image.Comments.TryGetValue(instruction.Addr, out var comment)) instruction.Comment = comment;
        return Result<IReadOnlyList<Instruction>>.Ok(function.Instructions);
    }
}
