using System.Globalization;

namespace CppSpy.Core.Il2Cpp;

public static class FieldLock
{
    private const uint Nop = 0xD503201F;

    public static Result<FieldLockPlan> Plan(BinaryImage image, Il2CppProgram program, UsageIndex usages, int fieldIndex, string value)
    {
        ushort attributes = program.FieldAttributes(fieldIndex);
        if ((attributes & 0x40) != 0) return Result<FieldLockPlan>.Fail("constant fields cannot be locked");
        bool isStatic = (attributes & 0x10) != 0;
        int owner = program.Index.FieldOwner(fieldIndex);
        if (owner < 0) return Result<FieldLockPlan>.Fail("cannot find the class that owns this field");
        int offset = program.FieldOffset(owner, fieldIndex - program.Meta.Types[owner].FieldStart);
        if (offset < 0 || (offset == 0 && !isStatic)) return Result<FieldLockPlan>.Fail("this field has no offset, so it cannot be locked");
        var type = program.TypeTable.Get(program.Meta.Fields[fieldIndex].TypeIndex);
        var read = ReadEncoder(type.Code, value);
        if (!read.IsOk) return Result<FieldLockPlan>.Fail(read.Error!);

        var uses = usages.FieldUses(fieldIndex);
        if (uses.Count == 0) return Result<FieldLockPlan>.Fail("no code reads or writes this field; run Analysis > Index Field Reads and Writes first");
        if (isStatic) return PlanSites(image, uses, offset, read.Value!);

        var functions = uses.Select(use => use.Function).Distinct().ToList();
        var patches = new List<FieldLockPatch>();
        int pairLoads = 0;
        foreach (ulong start in functions)
        {
            if (image.FunctionAt(start) is not { } function || function.Size == 0) continue;
            for (ulong address = function.Addr; address + 4 <= function.End; address += 4)
            {
                if (image.ReadAt(address, 4) is not { Length: 4 } memory) break;
                uint word = BitConverter.ToUInt32(memory.Span);
                if (Rewrite(address, word, offset, read.Value!) is { } patch) patches.Add(patch);
                else if (IsPairLoadAt(word, offset)) pairLoads++;
            }
        }
        if (patches.Count == 0) return Result<FieldLockPlan>.Fail($"no loads or stores at offset 0x{offset:X} were found in the {functions.Count} method(s) that use this field");
        return Result<FieldLockPlan>.Ok(new FieldLockPlan(patches, pairLoads));
    }

    private static Result<FieldLockPlan> PlanSites(BinaryImage image, IReadOnlyList<Use> uses, int offset, Func<Accessed, uint?> read)
    {
        var patches = new List<FieldLockPatch>();
        int missed = 0;
        foreach (ulong site in uses.Select(use => use.Site).Distinct())
        {
            if (image.ReadAt(site, 4) is { Length: 4 } memory && Rewrite(site, BitConverter.ToUInt32(memory.Span), offset, read) is { } patch) patches.Add(patch);
            else missed++;
        }
        if (missed > 0) return Result<FieldLockPlan>.Fail($"{missed} access(es) to this static field at offset 0x{offset:X} are not a plain load or store, so the lock would miss them");
        return Result<FieldLockPlan>.Ok(new FieldLockPlan(patches, 0));
    }

    internal static bool IsPairLoadAt(uint word, int fieldOffset)
    {
        if ((word & 0x3BC00000) != 0x29400000) return false;
        uint opc = word >> 30;
        int scale = opc switch
        {
            0 => 4,
            2 => 8,
            _ => 0,
        };
        if (scale == 0) return false;
        int first = ((int)(word << 10) >> 25) * scale;
        return first == fieldOffset || first + scale == fieldOffset;
    }

    internal static FieldLockPatch? Rewrite(ulong address, uint word, int offset, Func<Accessed, uint?> read)
    {
        if (PairStoreWithout(word, offset) is { } single) return new FieldLockPatch(address, BitConverter.GetBytes(single), true);
        if (Decode(word) is not { } access || access.Offset != offset) return null;
        if (access.IsStore) return new FieldLockPatch(address, BitConverter.GetBytes(Nop), true);
        return read(access) is { } replacement ? new FieldLockPatch(address, BitConverter.GetBytes(replacement), false) : null;
    }

    internal readonly record struct Accessed(int Offset, int Size, bool IsStore, bool IsFloat, int Register, bool Wide);

    internal static uint? PairStoreWithout(uint word, int fieldOffset)
    {
        if ((word & 0x3BC00000) != 0x29000000) return null;
        uint opc = word >> 30;
        bool isFloat = (word & 0x04000000) != 0;
        int scale = (isFloat, opc) switch
        {
            (false, 0) => 4,
            (false, 2) => 8,
            (true, 0) => 4,
            (true, 1) => 8,
            _ => 0,
        };
        if (scale == 0) return null;
        uint rn = (word >> 5) & 0x1F;
        if (rn == 31) return null;
        int first = ((int)(word << 10) >> 25) * scale;
        uint keep;
        int keepOffset;
        if (first == fieldOffset) { keep = (word >> 10) & 0x1F; keepOffset = first + scale; }
        else if (first + scale == fieldOffset) { keep = word & 0x1F; keepOffset = first; }
        else return null;
        uint size = scale == 8 ? 3u : 2u;
        uint vector = isFloat ? 0x04000000u : 0;
        if (keepOffset >= 0 && keepOffset % scale == 0 && keepOffset / scale <= 0xFFF)
            return 0x39000000u | (size << 30) | vector | ((uint)(keepOffset / scale) << 10) | (rn << 5) | keep;
        if (keepOffset is >= -256 and <= 255)
            return 0x38000000u | (size << 30) | vector | (((uint)keepOffset & 0x1FF) << 12) | (rn << 5) | keep;
        return null;
    }

    internal static Accessed? Decode(uint word)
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

    internal static Result<Func<Accessed, uint?>> ReadEncoder(byte code, string value)
    {
        value = value.Trim();
        switch (code)
        {
            case Et.Boolean:
                if (!bool.TryParse(value, out bool flag)) return Result<Func<Accessed, uint?>>.Fail($"expected true or false, got {value}");
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat ? null : HookBuilder.SingleMove(flag ? 1 : 0, access.Wide, (uint)access.Register));
            case Et.R4 or Et.R8:
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Result<Func<Accessed, uint?>>.Fail($"expected a number, got {value}");
                int size = code == Et.R8 ? 3 : 2;
                if (HookBuilder.IsPositiveZero(number)) return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat && access.Size == size ? HookBuilder.FloatZero(code == Et.R8, (uint)access.Register) : null);
                if (HookBuilder.FloatImmediate(number, code == Et.R8) is not { } imm8) return Result<Func<Accessed, uint?>>.Fail($"{value} cannot be loaded in one instruction; use a value like 0.5, 1, 2, 10 or 31");
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat && access.Size == size ? 0x1E201000u | ((code == Et.R8 ? 1u : 0u) << 22) | (imm8 << 13) | (uint)access.Register : null);
            case Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8:
                if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer)) return Result<Func<Accessed, uint?>>.Fail($"expected a whole number, got {value}");
                var (min, max) = IntegerRange(code);
                if (integer < min || integer > max) return Result<Func<Accessed, uint?>>.Fail($"expected a whole number from {min} to {max}, got {value}");
                if (HookBuilder.SingleMove(integer, code is Et.I8 or Et.U8, 0) is null) return Result<Func<Accessed, uint?>>.Fail($"{value} cannot be loaded in one instruction; use a value like 0x10000, 0x80000000 or -65537");
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat ? null : HookBuilder.SingleMove(integer, access.Wide, (uint)access.Register));
            default:
                if (value != "null") return Result<Func<Accessed, uint?>>.Fail("only bool, number and null locks are supported");
                return Result<Func<Accessed, uint?>>.Ok(access => access.IsFloat ? null : HookBuilder.SingleMove(0, access.Wide, (uint)access.Register));
        }
    }

    private static (long Min, long Max) IntegerRange(byte code) => code switch
    {
        Et.I1 => (-128, 127),
        Et.U1 => (0, 255),
        Et.I2 => (-32768, 32767),
        Et.U2 or Et.Char => (0, 65535),
        Et.I4 => (int.MinValue, int.MaxValue),
        Et.U4 => (0, uint.MaxValue),
        Et.U8 => (0, long.MaxValue),
        _ => (long.MinValue, long.MaxValue),
    };
}
