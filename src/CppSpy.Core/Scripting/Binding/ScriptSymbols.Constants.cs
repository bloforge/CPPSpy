using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class ScriptSymbols
{
    private const int LiteralField = 0x40;
    private Constants? _constants;

    public BoundLiteral? ConstantOf(FieldSymbol field)
    {
        if (field.FieldIndex < 0 || (Program.FieldAttributes(field.FieldIndex) & LiteralField) == 0) return null;
        _constants ??= new Constants(Program);
        if (!_constants.TryFieldDefault(field.FieldIndex, out var constant)) return null;
        object? value = _constants.Read(Program.TypeTable.Get(constant.TypeIndex), constant.DataIndex);
        return value is null && !field.Type.IsReference ? null : new BoundLiteral(field.Type, value);
    }
}
