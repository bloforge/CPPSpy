using System.Text;

namespace CppSpy.Core.Il2Cpp;

internal sealed class BuildNames
{
    private readonly Il2CppProgram _program;
    private readonly Func<int, string> _type, _method;

    public BuildNames(Il2CppProgram program, Func<int, string> type, Func<int, string> method)
    {
        _program = program;
        _type = type;
        _method = method;
    }

    public ulong Fingerprint(int methodIndex)
    {
        if (!_program.Image.IsArm64) return 0;
        ulong address = _program.Methods[methodIndex].Address;
        ulong size = _program.Image.FunctionAt(address)?.Size ?? 0;
        if (size == 0 || _program.Image.ReadAt(address, (int)Math.Min(size, int.MaxValue)) is not { } code) return 0;
        return CodeFingerprint.Compute(code.Span, address, Call, Data);
    }

    public string Type(TypeRef type)
    {
        var builder = new StringBuilder().Append(type.Code);
        if (type.ByRef) builder.Append('&');
        if (type.Element is { } element) builder.Append('[').Append(Type(element)).Append(']');
        if (type.TypeDef >= 0) builder.Append(':').Append(_type(type.TypeDef));
        foreach (var argument in type.Args) builder.Append('<').Append(Type(argument)).Append('>');
        if (type.GenericParam >= 0 && type.GenericParam < _program.Meta.GenericParams.Length) builder.Append('!').Append(_program.Meta.GenericParams[type.GenericParam].Num);
        return builder.ToString();
    }

    private string Call(ulong target)
    {
        if (_program.MethodsByAddress.TryGetValue(target, out var methods)) return methods.Count == 1 ? _method(methods[0]) : "shared";
        if (_program.GenericMethodsByAddress.TryGetValue(target, out var generics))
            return generics.Select(generic => generic.MethodDefIndex).Distinct().Count() == 1 ? _method(generics[0].MethodDefIndex) : "shared";
        return _program.Image.FunctionAt(target) is { } function && (function.FromSymbol || function.IsPlt) ? function.Name : "native";
    }

    private string Data(ulong address, int size)
    {
        if (!_program.TryDecodeUsage(address, out var kind, out int index)) return Constant(address, size);
        return kind switch
        {
            Il2CppProgram.UsageKind.StringLiteral => "\"" + _program.Meta.OriginalStringLiteral(index),
            Il2CppProgram.UsageKind.TypeInfo or Il2CppProgram.UsageKind.Type => Type(_program.TypeTable.Get(index)),
            Il2CppProgram.UsageKind.MethodDef when index < _program.Methods.Length => _method(index),
            Il2CppProgram.UsageKind.MethodRef when _program.Spec(index) is { } spec => _method(spec.MethodDefIndex),
            _ => "usage",
        };
    }

    private string Constant(ulong address, int size)
    {
        if (size == 0) return "address";
        var segment = _program.Image.Segments.FirstOrDefault(s => s.Type == "LOAD" && address >= s.Addr && address < s.Addr + s.FileSize);
        if (segment is null || segment.Flags.Contains('W') || _program.Image.ReadAt(address, size) is not { } bytes) return "data";
        return Convert.ToHexString(bytes.Span);
    }
}
