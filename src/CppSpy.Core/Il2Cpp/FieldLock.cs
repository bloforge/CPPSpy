using System.Globalization;

namespace CppSpy.Core.Il2Cpp;

public static class FieldLock
{
    private const uint Nop = 0xD503201F;

    public static Result<List<FieldLockPatch>> Plan(BinaryImage image, Il2CppProgram program, UsageIndex usages, int fieldIndex, string value)
    {
        if ((program.FieldAttributes(fieldIndex) & 0x50) != 0) return Result<List<FieldLockPatch>>.Fail("static and constant fields cannot be locked yet");
        int owner = program.Index.FieldOwner(fieldIndex);
        if (owner < 0) return Result<List<FieldLockPatch>>.Fail("cannot find the class that owns this field");
        int offset = program.FieldOffset(owner, fieldIndex - program.Meta.Types[owner].FieldStart);
        if (offset <= 0) return Result<List<FieldLockPatch>>.Fail("this field has no instance offset, so it cannot be locked");
        var type = program.TypeTable.Get(program.Meta.Fields[fieldIndex].TypeIndex);
        var read = ReadEncoder(type.Code, value);
        if (!read.IsOk) return Result<List<FieldLockPatch>>.Fail(read.Error!);

        var functions = usages.FieldUses(fieldIndex).Select(use => use.Function).Distinct().ToList();
        if (functions.Count == 0) return Result<List<FieldLockPatch>>.Fail("no code reads or writes this field; run IL2CPP > Index Field Reads and Writes first");

        var patches = new List<FieldLockPatch>();
        foreach (ulong start in functions)
        {
            if (image.FunctionAt(start) is not { } function || function.Size == 0) continue;
            for (ulong address = function.Addr; address + 4 <= function.End; address += 4)
            {
                if (image.ReadAt(address, 4) is not { Length: 4 } memory) break;
                uint word = BitConverter.ToUInt32(memory.Span);
                if (Decode(word) is not { } access || access.Offset != offset) continue;
                if (access.IsStore) patches.Add(new FieldLockPatch(address, BitConverter.GetBytes(Nop), true));
                else if (read.Value!(access) is { } replacement) patches.Add(new FieldLockPatch(address, BitConverter.GetBytes(replacement), false));
            }
        }
        if (patches.Count == 0) return Result<List<FieldLockPatch>>.Fail($"no loads or stores at offset 0x{offset:X} were found in the {functions.Count} method(s) that use this field");
        return Result<List<FieldLockPatch>>.Ok(patches);
    }

    private readonly record struct Accessed(int Offset, int Size, bool IsStore, bool IsFloat, int Register, bool Wide);

    private static Accessed? Decode(uint word)
    {
        bool scaled = (word & 0x3B000000) == 0x39000000;
        bool unscaled = (word & 0x3B200C00) == 0x38000000;
        if (!scaled && !unscaled) return null;
        if (((word >> 5) & 0x1F) == 31) return null;
        int size = (int)(word >> 30);
        bool isFloat = (word & 0x04000000) != 0;
        uint opc = (word >> 22) & 3;
        if (isFloat && opc > 1) return null;
        if (!isFloat && size == 3 && opc == 2) return null;
        int offset = scaled ? (int)((word >> 10) & 0xFFF) << size : (int)(word << 11) >> 23;
        bool wide = size == 3 || (!isFloat && opc == 2);
        return new Accessed(offset, size, opc == 0, isFloat, (int)(word & 0x1F), wide);
    }

    private static Result<Func<Accessed, uint?>> ReadEncoder(byte code, string value)
    {
        value = value.Trim();
        switch (code)
        {
            case Et.Boolean:
                if (!bool.TryParse(value, out bool flag)) return Result<Func<Accessed, uint?>>.Fail($"expected true or false, got {value}");
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat ? null : Movz(access, flag ? 1 : 0));
            case Et.R4 or Et.R8:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Result<Func<Accessed, uint?>>.Fail($"expected a number, got {value}");
                if (FloatImmediate(number, code == Et.R8) is not { } imm8) return Result<Func<Accessed, uint?>>.Fail($"{value} cannot be loaded in one instruction; use a value like 0.5, 1, 2, 10 or 31");
                int size = code == Et.R8 ? 3 : 2;
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat && access.Size == size ? 0x1E201000u | ((code == Et.R8 ? 1u : 0u) << 22) | (imm8 << 13) | (uint)access.Register : null);
            case Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8:
                if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer)) return Result<Func<Accessed, uint?>>.Fail($"expected a whole number, got {value}");
                var (min, max) = IntegerRange(code);
                if (integer < min || integer > max) return Result<Func<Accessed, uint?>>.Fail($"expected a whole number from {min} to {max}, got {value}");
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat ? null : Movz(access, integer));
            default:
                if (value != "null") return Result<Func<Accessed, uint?>>.Fail("only bool, number and null locks are supported");
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat ? null : Movz(access, 0));
        }
    }

    private static (long Min, long Max) IntegerRange(byte code) => code switch
    {
        Et.I1 => (-128, 127),
        Et.U1 => (0, 255),
        Et.I2 => (-32768, 32767),
        Et.U2 or Et.Char => (0, 65535),
        _ => (-65536, 65535),
    };

    private static uint Movz(Accessed access, long value)
    {
        uint wide = access.Wide ? 0x80000000u : 0;
        if (value >= 0) return 0x52800000u | wide | ((uint)value << 5) | (uint)access.Register;
        return 0x12800000u | wide | ((uint)(~value & 0xFFFF) << 5) | (uint)access.Register;
    }

    private static uint? FloatImmediate(double number, bool isDouble)
    {
        for (uint imm8 = 0; imm8 < 256; imm8++)
        {
            uint a = imm8 >> 7, b = (imm8 >> 6) & 1, cd = (imm8 >> 4) & 3, efgh = imm8 & 0xF;
            if (isDouble)
            {
                ulong bits = ((ulong)a << 63) | ((ulong)(b ^ 1) << 62) | ((b == 1 ? 0xFFUL : 0) << 54) | ((ulong)cd << 52) | ((ulong)efgh << 48);
                if (BitConverter.UInt64BitsToDouble(bits) == number) return imm8;
            }
            else
            {
                uint bits = (a << 31) | ((b ^ 1) << 30) | ((b == 1 ? 0x1Fu : 0) << 25) | (cd << 23) | (efgh << 19);
                if (BitConverter.UInt32BitsToSingle(bits) == (float)number) return imm8;
            }
        }
        return null;
    }
}
