using System.Globalization;

namespace CppSpy.Core.Il2Cpp;

public static class HookAsm
{
    private const string Original = "{original}";

    internal readonly record struct ArgumentSlot(int Register, bool IsFloat, bool Wide);

    public static Result<string> ScaleReturn(Il2CppProgram program, MethodInfo method, string factor)
    {
        var type = program.TypeTable.Get(method.Def.ReturnType);
        string typeName = program.TypeTable.Name(type);
        if (typeName == "void") return Result<string>.Fail($"{method.Name} returns void, so there is no value to multiply");
        if (HookBuilder.IsEnum(program, type)) return Result<string>.Fail($"{typeName} is an enum, so its value cannot be multiplied");
        return ScaleText(type.Code, factor.Trim());
    }

    internal static Result<string> ScaleText(byte code, string factor)
    {
        var lines = new List<string> { "stp x29, x30, [sp, #-16]!", $"bl {Original}" };
        switch (code)
        {
            case Et.I4 or Et.U4 or Et.I8 or Et.U8 or Et.I or Et.U:
                if (IntegerFactor(factor) is not { } integer) return Result<string>.Fail($"{factor} cannot scale a whole number; use a whole number such as 2 or 3, or one over one, such as 0.5 or 0.25");
                bool wide = code is Et.I8 or Et.U8 or Et.I or Et.U;
                bool unsigned = code is Et.U4 or Et.U8 or Et.U;
                if (!wide && (integer.Value < int.MinValue || integer.Value > uint.MaxValue)) return Result<string>.Fail($"{factor} does not fit in a 32-bit whole number");
                lines.AddRange(LoadBits(wide ? "x9" : "w9", wide ? (ulong)integer.Value : (uint)integer.Value, wide));
                string op = integer.Divide ? (unsigned ? "udiv" : "sdiv") : "mul";
                string r = wide ? "x" : "w";
                lines.Add($"{op} {r}0, {r}0, {r}9");
                break;
            case Et.R4 or Et.R8:
                if (!double.TryParse(HookBuilder.TrimSuffix(factor), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Result<string>.Fail($"expected a number, got {factor}");
                bool isDouble = code == Et.R8;
                ulong bits = isDouble ? BitConverter.DoubleToUInt64Bits(number) : BitConverter.SingleToUInt32Bits((float)number);
                lines.AddRange(LoadBits(isDouble ? "x9" : "w9", bits, isDouble));
                lines.Add(isDouble ? "fmov d1, x9" : "fmov s1, w9");
                lines.Add(isDouble ? "fmul d0, d0, d1" : "fmul s0, s0, s1");
                break;
            default:
                return Result<string>.Fail("only int, long, float and double returns can be multiplied");
        }
        lines.Add("ldp x29, x30, [sp], #16");
        lines.Add("ret");
        return Result<string>.Ok(string.Join("\n", lines));
    }

    private static (long Value, bool Divide)? IntegerFactor(string factor)
    {
        if (!double.TryParse(HookBuilder.TrimSuffix(factor), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return null;
        if (number == Math.Floor(number) && Math.Abs(number) < long.MaxValue) return ((long)number, false);
        if (number <= 0) return null;
        double reciprocal = 1 / number;
        long divisor = (long)Math.Round(reciprocal);
        if (divisor < 2 || Math.Abs(reciprocal - divisor) > 1e-9) return null;
        return (divisor, true);
    }

    public static Result<string> SetArgument(Il2CppProgram program, MethodInfo method, int parameter, string value)
    {
        var def = method.Def;
        if (parameter < 0 || parameter >= def.ParameterCount) return Result<string>.Fail($"{method.Name} has {def.ParameterCount} parameter(s), numbered from 0");
        var codes = new List<byte>();
        for (int index = 0; index < def.ParameterCount; index++)
            codes.Add(ParameterCode(program, program.TypeTable.Get(program.Meta.Parameters[def.ParameterStart + index].TypeIndex)));
        var layout = Layout(codes, method.IsStatic);
        if (!layout.IsOk) return Result<string>.Fail(layout.Error!);
        var type = program.TypeTable.Get(program.Meta.Parameters[def.ParameterStart + parameter].TypeIndex);
        long? member = HookBuilder.IsEnum(program, type) ? new Constants(program).EnumValue(type.TypeDef, Bare(value)) : null;
        var lines = new List<string> { "stp x29, x30, [sp, #-16]!" };
        var loaded = ArgumentLines(layout.Value![parameter], codes[parameter], value.Trim(), member, program.TypeTable.Name(type));
        if (!loaded.IsOk) return Result<string>.Fail(loaded.Error!);
        lines.AddRange(loaded.Value!);
        lines.Add($"bl {Original}");
        lines.Add("ldp x29, x30, [sp], #16");
        lines.Add("ret");
        return Result<string>.Ok(string.Join("\n", lines));
    }

    private static string Bare(string value) => value.Contains('.') ? value[(value.LastIndexOf('.') + 1)..] : value;

    internal static byte ParameterCode(Il2CppProgram program, TypeRef type) =>
        HookBuilder.IsEnum(program, type) ? new Constants(program).UnderlyingCode(type.TypeDef) : type.IsValueType ? Et.ValueType : type.Code;

    internal static Result<List<ArgumentSlot>> Layout(IReadOnlyList<byte> codes, bool isStatic)
    {
        var slots = new List<ArgumentSlot>(codes.Count);
        int integers = isStatic ? 0 : 1, floats = 0;
        foreach (byte code in codes)
        {
            if (code == Et.ValueType) return Result<List<ArgumentSlot>>.Fail("struct parameters cannot be set; only numbers, bools and null");
            if (code is Et.R4 or Et.R8)
            {
                if (floats == 8) return Result<List<ArgumentSlot>>.Fail("more than eight float parameters cannot be set");
                slots.Add(new ArgumentSlot(floats++, true, code == Et.R8));
                continue;
            }
            if (integers == 8) return Result<List<ArgumentSlot>>.Fail("more than eight integer parameters cannot be set");
            bool wide = code is not (Et.Boolean or Et.Char or Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.I4 or Et.U4);
            slots.Add(new ArgumentSlot(integers++, false, wide));
        }
        return Result<List<ArgumentSlot>>.Ok(slots);
    }

    internal static Result<List<string>> ArgumentLines(ArgumentSlot slot, byte code, string value, long? member, string typeName)
    {
        if (value == "null")
        {
            if (slot.IsFloat) return Result<List<string>>.Fail($"{typeName} cannot be null");
            return Result<List<string>>.Ok(LoadBits($"x{slot.Register}", 0, true).ToList());
        }
        if (code == Et.Boolean)
        {
            if (slot.IsFloat || HookBuilder.ParseBool(value) is not { } flag) return Result<List<string>>.Fail($"expected true or false, got {value}");
            return Result<List<string>>.Ok(LoadBits($"w{slot.Register}", flag ? 1UL : 0UL, false).ToList());
        }
        if (code is Et.R4 or Et.R8)
        {
            if (!slot.IsFloat) return Result<List<string>>.Fail($"{typeName} is a float, so it cannot be loaded into an integer register");
            if (!double.TryParse(HookBuilder.TrimSuffix(value), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Result<List<string>>.Fail($"expected a number, got {value}");
            bool isDouble = code == Et.R8;
            ulong bits = isDouble ? BitConverter.DoubleToUInt64Bits(number) : BitConverter.SingleToUInt32Bits((float)number);
            var lines = LoadBits(isDouble ? "x9" : "w9", bits, isDouble).ToList();
            lines.Add(isDouble ? $"fmov d{slot.Register}, x9" : $"fmov s{slot.Register}, w9");
            return Result<List<string>>.Ok(lines);
        }
        if (slot.IsFloat) return Result<List<string>>.Fail($"{typeName} is not a float, so it cannot be loaded into a float register");
        byte parseCode = code is Et.I1 or Et.U1 or Et.I2 or Et.U2 or Et.Char or Et.I4 or Et.U4 or Et.I8 or Et.U8 or Et.I or Et.U ? code : Et.I8;
        long integer;
        if (member is { } named) integer = named;
        else if (HookBuilder.ParseInteger(value, parseCode) is { } parsed) integer = parsed;
        else return Result<List<string>>.Fail($"expected a whole number, null or a member name, got {value}");
        if (!HookBuilder.InRange(integer, parseCode)) return Result<List<string>>.Fail($"{value} does not fit in {typeName}");
        string register = slot.Wide ? $"x{slot.Register}" : $"w{slot.Register}";
        return Result<List<string>>.Ok(LoadBits(register, slot.Wide ? (ulong)integer : (uint)integer, slot.Wide).ToList());
    }

    internal static IEnumerable<string> LoadBits(string register, ulong bits, bool wide)
    {
        int parts = wide ? 4 : 2;
        bool first = true;
        for (int part = 0; part < parts; part++)
        {
            ulong chunk = (bits >> (16 * part)) & 0xFFFF;
            if (!first && chunk == 0) continue;
            yield return first
                ? $"movz {register}, #{chunk}"
                : $"movk {register}, #{chunk}, lsl #{16 * part}";
            first = false;
        }
    }

    public static string ArgumentInput(int index, string value) => $"{index}={value}";

    public static Result<(int Index, string Value)> SplitArgument(string input)
    {
        int equals = input.IndexOf('=', StringComparison.Ordinal);
        if (equals < 0 || !int.TryParse(input.AsSpan(0, equals), NumberStyles.None, CultureInfo.InvariantCulture, out int index)) return Result<(int Index, string Value)>.Fail("expected a parameter number and a value");
        return Result<(int Index, string Value)>.Ok((index, input[(equals + 1)..]));
    }
}
