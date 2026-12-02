namespace CppSpy.Core.Il2Cpp;

public static class HookBuilder
{
    private const uint Ret = 0xD65F03C0;

    public static Result<byte[]> ReturnValue(Il2CppProgram program, MethodInfo method, string value)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        var words = new List<uint>();
        switch (type.Code)
        {
            case Et.Void:
                break;
            case Et.Boolean:
                if (!bool.TryParse(value, out bool flag)) return Result<byte[]>.Fail($"expected true or false, got {value}");
                words.Add(0x52800000u | (flag ? 1u << 5 : 0));
                break;
            case Et.R4:
                if (!float.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out float single)) return Result<byte[]>.Fail($"expected a number, got {value}");
                words.AddRange(Move(9, BitConverter.SingleToUInt32Bits(single), wide: false));
                words.Add(0x1E270000u | (9u << 5));
                break;
            case Et.R8:
                if (!double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out double number)) return Result<byte[]>.Fail($"expected a number, got {value}");
                words.AddRange(Move(9, BitConverter.DoubleToUInt64Bits(number), wide: true));
                words.Add(0x9E670000u | (9u << 5));
                break;
            case Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8:
                if (!long.TryParse(value, out long integer)) return Result<byte[]>.Fail($"expected a whole number, got {value}");
                words.AddRange(Move(0, (ulong)integer, wide: type.Code is Et.I8 or Et.U8));
                break;
            default:
                if (value != "null") return Result<byte[]>.Fail($"{program.TypeTable.Name(type)} can only return null");
                words.Add(0xAA1F03E0);
                break;
        }
        words.Add(Ret);
        return Result<byte[]>.Ok(words.SelectMany(BitConverter.GetBytes).ToArray());
    }

    public static Result<byte[]> DefaultReturn(Il2CppProgram program, MethodInfo method)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        string value = type.Code switch
        {
            Et.Void => "",
            Et.Boolean => "false",
            Et.R4 or Et.R8 or Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8 => "0",
            Et.ValueType => "",
            _ => "null",
        };
        if (type.Code == Et.ValueType) return Result<byte[]>.Fail($"{program.TypeTable.Name(type)} is a struct, so it has no safe default");
        return ReturnValue(program, method, value);
    }

    public static bool IsStubbable(MethodInfo method) =>
        method.Address != 0 && method.Name is not ".ctor" and not ".cctor";

    private static IEnumerable<uint> Move(uint register, ulong value, bool wide)
    {
        uint movz = wide ? 0xD2800000u : 0x52800000u;
        uint movk = wide ? 0xF2800000u : 0x72800000u;
        int parts = wide ? 4 : 2;
        yield return movz | ((uint)(value & 0xFFFF) << 5) | register;
        for (int part = 1; part < parts; part++)
        {
            uint chunk = (uint)((value >> (16 * part)) & 0xFFFF);
            if (chunk != 0) yield return movk | ((uint)part << 21) | (chunk << 5) | register;
        }
    }
}
