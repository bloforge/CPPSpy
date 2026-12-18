using System.Globalization;

namespace CppSpy.Core.Il2Cpp;

public static class HookBuilder
{
    private const uint Ret = 0xD65F03C0;

    private const uint Nop = 0xD503201F;

    public static Result<uint> CallReplacement(Il2CppProgram program, MethodInfo method, string value)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        var (code, member) = Resolve(program, type, value);
        return SingleWord(code, value, member, program.TypeTable.Name(type), type.IsValueType && !IsEnum(program, type));
    }

    internal static Result<uint> SingleWord(byte code, string value, long? member, string typeName, bool isStruct)
    {
        switch (code)
        {
            case Et.Void:
                return value.Length == 0 ? Result<uint>.Ok(Nop) : Result<uint>.Fail("void methods have no value to return");
            case Et.Boolean:
                if (ParseBool(value) is not { } flag) return Result<uint>.Fail($"expected true or false, got {value}");
                return Result<uint>.Ok(0x52800000u | (flag ? 1u << 5 : 0));
            case Et.R4 or Et.R8:
                if (!double.TryParse(TrimSuffix(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Result<uint>.Fail($"expected a number, got {value}");
                if (IsPositiveZero(number)) return Result<uint>.Ok(FloatZero(code == Et.R8, 0));
                if (FloatImmediate(number, code == Et.R8) is not { } imm8) return Result<uint>.Fail($"{value} cannot be loaded in one instruction; use a value like 0.5, 1, 2, 10 or 31");
                return Result<uint>.Ok(0x1E201000u | ((code == Et.R8 ? 1u : 0u) << 22) | (imm8 << 13));
            case Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8 or Et.I or Et.U:
                long integer;
                if (member is { } named) integer = named;
                else if (ParseInteger(value, code) is { } parsed) integer = parsed;
                else return Result<uint>.Fail($"expected a whole number{Range(code)}, got {value}");
                if (!InRange(integer, code)) return Result<uint>.Fail($"{value} does not fit in {typeName}{Range(code)}");
                if (SingleMove(integer, code is Et.I8 or Et.U8 or Et.I or Et.U, 0) is not { } single) return Result<uint>.Fail($"{value} cannot be loaded in one instruction; use a value like 0x10000, 0x80000000 or -65537");
                return Result<uint>.Ok(single);
            default:
                if (isStruct) return Result<uint>.Fail($"{typeName} is a struct, so a call to it cannot be replaced by a value");
                return value == "null" ? Result<uint>.Ok(0xAA1F03E0) : Result<uint>.Fail($"{typeName} can only return null");
        }
    }

    internal static bool IsPositiveZero(double number) => number == 0 && !double.IsNegative(number);

    internal static uint FloatZero(bool isDouble, uint register) => (isDouble ? 0x9E6703E0u : 0x1E2703E0u) | register;

    internal static uint? SingleMove(long value, bool wide, uint register)
    {
        if (!wide && value is < int.MinValue or > uint.MaxValue) return null;
        ulong bits = wide ? (ulong)value : (uint)value;
        ulong inverted = wide ? ~bits : ~bits & 0xFFFFFFFFUL;
        if (value >= 0) return OnePart(0x52800000u, bits, wide, register) ?? OnePart(0x12800000u, inverted, wide, register);
        return OnePart(0x12800000u, inverted, wide, register) ?? OnePart(0x52800000u, bits, wide, register);
    }

    private static uint? OnePart(uint opcode, ulong bits, bool wide, uint register)
    {
        int lone = 0, count = 0;
        for (int part = 0; part < (wide ? 4 : 2); part++)
        {
            if (((bits >> (16 * part)) & 0xFFFF) == 0) continue;
            lone = part;
            count++;
        }
        if (count > 1) return null;
        return opcode | (wide ? 0x80000000u : 0) | (uint)lone << 21 | (uint)((bits >> (16 * lone)) & 0xFFFF) << 5 | register;
    }

    internal static uint? FloatImmediate(double number, bool isDouble)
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

    private static (byte Code, long? Member) Resolve(Il2CppProgram program, TypeRef type, string value)
    {
        if (!IsEnum(program, type)) return (type.Code, null);
        var constants = new Constants(program);
        string bare = value.Contains('.') ? value[(value.LastIndexOf('.') + 1)..] : value;
        return (constants.UnderlyingCode(type.TypeDef), constants.EnumValue(type.TypeDef, bare));
    }

    public static Result<byte[]> ReturnValue(Il2CppProgram program, MethodInfo method, string value)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        var (code, member) = Resolve(program, type, value);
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
                if (Components(program, type) is not { } components) return Result<byte[]>.Fail($"{program.TypeTable.Name(type)} is a struct; only skip is safe for it when the method returns void");
                var floats = StructWords(components, value, program.TypeTable.Name(type));
                if (!floats.IsOk) return Result<byte[]>.Fail(floats.Error!);
                words.AddRange(floats.Value!);
                break;
            default:
                if (value != "null") return Result<byte[]>.Fail($"{program.TypeTable.Name(type)} can only return null");
                words.Add(0xAA1F03E0);
                break;
        }
        words.Add(Ret);
        return Result<byte[]>.Ok(words.SelectMany(BitConverter.GetBytes).ToArray());
    }

    public static Result<byte[]> DefaultReturn(Il2CppProgram program, MethodInfo method) => ReturnValue(program, method, DefaultValue(program, method));

    public static string DefaultValue(Il2CppProgram program, MethodInfo method)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        if (Components(program, type) is { } components) return string.Join(", ", Enumerable.Repeat("0", components.Count));
        byte code = IsEnum(program, type) ? new Constants(program).UnderlyingCode(type.TypeDef) : type.Code;
        return code switch
        {
            Et.Void => "",
            Et.Boolean => "false",
            Et.R4 or Et.R8 or Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8 or Et.I or Et.U => "0",
            _ => "null",
        };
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
            _ when Components(program, type) is { } components => $"returns {name}: {components.Count} numbers in field order, such as {DefaultValue(program, method)}",
            _ when type.IsValueType => $"returns {name}, a struct: it cannot be hooked to a value",
            _ => $"returns {name}: only null",
        };
    }

    public static bool IsStubbable(MethodInfo method) =>
        method.Address != 0 && method.Name is not ".ctor" and not ".cctor";

    private static IReadOnlyList<byte>? Components(Il2CppProgram program, TypeRef type)
    {
        if (type.Code != Et.ValueType || type.TypeDef < 0 || type.TypeDef >= program.Meta.Types.Length) return null;
        var fields = program.TypeFields(type.TypeDef)
            .Select(index => (Code: program.TypeTable.Get(program.Meta.Fields[index].TypeIndex).Code, IsStatic: (program.FieldAttributes(index) & 0x10) != 0))
            .ToList();
        return HfaComponents(fields);
    }

    internal static IReadOnlyList<byte>? HfaComponents(IReadOnlyList<(byte Code, bool IsStatic)> fields)
    {
        var instance = fields.Where(field => !field.IsStatic).Select(field => field.Code).ToList();
        if (instance.Count is 0 or > 4 || instance[0] is not (Et.R4 or Et.R8)) return null;
        return instance.All(code => code == instance[0]) ? instance : null;
    }

    internal static Result<List<uint>> StructWords(IReadOnlyList<byte> components, string value, string typeName)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != components.Count) return Result<List<uint>>.Fail($"{typeName} needs {components.Count} numbers separated by commas, got {value}");
        var words = new List<uint>();
        for (int index = 0; index < parts.Length; index++)
        {
            bool isDouble = components[index] == Et.R8;
            if (!double.TryParse(TrimSuffix(parts[index]), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Result<List<uint>>.Fail($"expected a number, got {parts[index]}");
            ulong bits = isDouble ? BitConverter.DoubleToUInt64Bits(number) : BitConverter.SingleToUInt32Bits((float)number);
            words.AddRange(Move(9, bits, wide: isDouble));
            words.Add((isDouble ? 0x9E670000u : 0x1E270000u) | (9u << 5) | (uint)index);
        }
        return Result<List<uint>>.Ok(words);
    }

    internal static bool IsEnum(Il2CppProgram program, TypeRef type) =>
        type.Code == Et.ValueType && type.TypeDef >= 0 && type.TypeDef < program.Types.Length && program.Types[type.TypeDef].IsEnum;

    internal static bool? ParseBool(string value) => value.ToLowerInvariant() switch
    {
        "true" or "1" or "yes" or "on" => true,
        "false" or "0" or "no" or "off" => false,
        _ => null,
    };

    internal static string TrimSuffix(string value) =>
        value.Length > 1 && value[^1] is 'f' or 'F' or 'd' or 'D' ? value[..^1] : value;

    internal static long? ParseInteger(string value, byte code)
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

    internal static bool InRange(long value, byte code) => code switch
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

    internal static IEnumerable<uint> Move(uint register, ulong value, bool wide)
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
