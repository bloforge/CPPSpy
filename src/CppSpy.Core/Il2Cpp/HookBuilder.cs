using System.Globalization;

namespace CppSpy.Core.Il2Cpp;

public static class HookBuilder
{
    private const uint Ret = 0xD65F03C0;

    public static Result<byte[]> ReturnValue(Il2CppProgram program, MethodInfo method, string value)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        byte code = type.Code;
        long? member = null;
        if (IsEnum(program, type))
        {
            var constants = new Constants(program);
            code = constants.UnderlyingCode(type.TypeDef);
            string bare = value.Contains('.') ? value[(value.LastIndexOf('.') + 1)..] : value;
            member = constants.EnumValue(type.TypeDef, bare);
        }
        var words = new List<uint>();
        switch (code)
        {
            case Et.Void:
                if (value.Length > 0) return Result<byte[]>.Fail("void methods have no value to return");
                break;
            case Et.Boolean:
                if (ParseBool(value) is not { } flag) return Result<byte[]>.Fail($"expected true or false, got {value}");
                words.Add(0x52800000u | (flag ? 1u << 5 : 0));
                break;
            case Et.R4:
                if (!double.TryParse(TrimSuffix(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double single)) return Result<byte[]>.Fail($"expected a number, got {value}");
                words.AddRange(Move(9, BitConverter.SingleToUInt32Bits((float)single), wide: false));
                words.Add(0x1E270000u | (9u << 5));
                break;
            case Et.R8:
                if (!double.TryParse(TrimSuffix(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Result<byte[]>.Fail($"expected a number, got {value}");
                words.AddRange(Move(9, BitConverter.DoubleToUInt64Bits(number), wide: true));
                words.Add(0x9E670000u | (9u << 5));
                break;
            case Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8 or Et.I or Et.U:
                long integer;
                if (member is { } named) integer = named;
                else if (ParseInteger(value, code) is { } parsed) integer = parsed;
                else return Result<byte[]>.Fail(IsEnum(program, type)
                    ? $"{value} is not a member of {program.TypeTable.Name(type)} or a whole number"
                    : $"expected a whole number{Range(code)}, got {value}");
                if (!InRange(integer, code)) return Result<byte[]>.Fail($"{value} does not fit in {program.TypeTable.Name(type)}{Range(code)}");
                words.AddRange(Move(0, (ulong)integer, wide: code is Et.I8 or Et.U8 or Et.I or Et.U));
                break;
            case Et.ValueType or Et.GenericInst when type.IsValueType:
                return Result<byte[]>.Fail($"{program.TypeTable.Name(type)} is a struct; only skip is safe for it when the method returns void");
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
        byte code = IsEnum(program, type) ? new Constants(program).UnderlyingCode(type.TypeDef) : type.Code;
        string value = code switch
        {
            Et.Void => "",
            Et.Boolean => "false",
            Et.R4 or Et.R8 or Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8 or Et.I or Et.U => "0",
            _ => "null",
        };
        return ReturnValue(program, method, value);
    }

    public static string Hint(Il2CppProgram program, MethodInfo method)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        string name = program.TypeTable.Name(type);
        if (IsEnum(program, type)) return $"returns {name}: a member name or a whole number";
        return type.Code switch
        {
            Et.Void => "returns void: leave empty to skip the body",
            Et.Boolean => "returns bool: true or false",
            Et.R4 or Et.R8 => $"returns {name}: a number such as 1.5",
            Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8 or Et.I or Et.U => $"returns {name}: a whole number{Range(type.Code)}, 0x hex is fine",
            _ when type.IsValueType => $"returns {name}, a struct: it cannot be hooked to a value",
            _ => $"returns {name}: only null",
        };
    }

    public static bool IsStubbable(MethodInfo method) =>
        method.Address != 0 && method.Name is not ".ctor" and not ".cctor";

    private static bool IsEnum(Il2CppProgram program, TypeRef type) =>
        type.Code == Et.ValueType && type.TypeDef >= 0 && type.TypeDef < program.Types.Length && program.Types[type.TypeDef].IsEnum;

    private static bool? ParseBool(string value) => value.ToLowerInvariant() switch
    {
        "true" or "1" or "yes" or "on" => true,
        "false" or "0" or "no" or "off" => false,
        _ => null,
    };

    private static string TrimSuffix(string value) =>
        value.Length > 1 && value[^1] is 'f' or 'F' or 'd' or 'D' ? value[..^1] : value;

    private static long? ParseInteger(string value, byte code)
    {
        if (code == Et.Char && value.Length == 3 && value[0] == '\'' && value[2] == '\'') return value[1];
        bool negative = value.StartsWith('-');
        string digits = negative ? value[1..] : value;
        if (digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!ulong.TryParse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong hex)) return null;
            return negative ? -(long)hex : (long)hex;
        }
        if (code is Et.U8 or Et.U && ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong unsigned)) return (long)unsigned;
        return long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number) ? number : null;
    }

    private static bool InRange(long value, byte code) => code switch
    {
        Et.I1 => value is >= sbyte.MinValue and <= sbyte.MaxValue,
        Et.U1 => value is >= 0 and <= byte.MaxValue,
        Et.I2 => value is >= short.MinValue and <= short.MaxValue,
        Et.U2 or Et.Char => value is >= 0 and <= ushort.MaxValue,
        Et.I4 => value is >= int.MinValue and <= int.MaxValue,
        Et.U4 => value is >= 0 and <= uint.MaxValue,
        _ => true,
    };

    private static string Range(byte code) => code switch
    {
        Et.I1 => " from -128 to 127",
        Et.U1 => " from 0 to 255",
        Et.I2 => " from -32768 to 32767",
        Et.U2 or Et.Char => " from 0 to 65535",
        Et.I4 => " from -2147483648 to 2147483647",
        Et.U4 => " from 0 to 4294967295",
        _ => "",
    };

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
