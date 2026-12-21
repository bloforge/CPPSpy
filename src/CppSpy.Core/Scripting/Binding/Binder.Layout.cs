using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private void LayoutFields(ClassScope scope, TextSpan span)
    {
        uint parent = scope.BaseType is { Kind: CsTypeKind.Class, TypeDef: >= 0 } baseType ? _symbols.InstanceSize(baseType.TypeDef) : 0x10;
        var instance = new List<int>();
        var storage = new List<(uint Size, uint Align)>();
        for (int i = 0; i < scope.Fields.Count; i++)
        {
            if (scope.Fields[i].IsStatic) continue;
            if (_symbols.StorageOf(scope.Fields[i].Type) is not { } slot)
            {
                Unsupported(span, $"field {scope.Fields[i].Name} has a type that is not supported in scripts yet");
                return;
            }
            instance.Add(i);
            storage.Add(slot);
        }
        var placed = ScriptFieldLayout.Place(parent, storage);
        for (int i = 0; i < instance.Count; i++)
            scope.Fields[instance[i]] = scope.Fields[instance[i]] with { Offset = placed.Offsets[i] };
    }
}
