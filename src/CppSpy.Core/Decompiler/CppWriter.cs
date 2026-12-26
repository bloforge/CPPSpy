using System.Globalization;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed class CppWriter
{
    private readonly Il2CppProgram _p;
    private readonly MethodDecompiler _dec;
    private readonly Il2CppModel _m;
    private SourceBuilder _sb = new();

    public Func<int, IReadOnlyDictionary<string, string>>? ParameterRenames { get; init; }

    public bool Offsets { get; init; } = true;

    public CppWriter(Il2CppProgram program, MethodDecompiler decompiler)
    {
        _p = program;
        _dec = decompiler;
        _m = decompiler.Environment.Model;
    }

    public SourceDoc WriteType(int typeDef, bool includeBodies = true)
    {
        _sb = new SourceBuilder();
        var typeInfo = _p.Types[typeDef];
        string image = typeInfo.ImageIndex >= 0 ? _p.Images[typeInfo.ImageIndex].Name : "";
        _sb.Line($"// {_p.TypeName(typeDef, full: true)}   ({image})");
        _sb.Line("// C++ in the style of Unity's IL2CPP output, rebuilt from the compiled code and the metadata.");
        _sb.Line();
        EmitTypeAndNested(typeDef, includeBodies);
        return _sb.Build();
    }

    private void EmitTypeAndNested(int typeDef, bool includeBodies)
    {
        EmitType(typeDef, includeBodies);
        foreach (int nested in _p.Types[typeDef].Nested.OrderBy(n => n))
        {
            _sb.Line();
            EmitTypeAndNested(nested, includeBodies);
        }
    }

    public SourceDoc WriteMethod(int methodIndex, bool includeBodies = true)
    {
        _sb = new SourceBuilder();
        var methodInfo = _p.Methods[methodIndex];
        _sb.Line($"// {_p.TypeName(methodInfo.TypeIndex, full: true)}::{_p.Names.Method(methodIndex)}");
        EmitMethod(methodInfo, includeBodies);
        return _sb.Build();
    }

    private void EmitType(int typeDef, bool includeBodies = true)
    {
        var info = _p.Types[typeDef];
        var layout = _m.Layout(typeDef);
        string name = CppNames.TypeStruct(_p, typeDef);
        _sb.AnchorType(typeDef);

        if (info.IsEnum)
        {
            EmitEnum(typeDef, name);
            return;
        }

        _sb.Write("struct ");
        _sb.Ref(name, RefKind.Type, typeDef);
        int parent = _m.ParentOf(typeDef);
        if (parent >= 0 && !info.IsValueType && !_m.IsSystemType(parent, "Object")) { _sb.Write(" : "); _sb.Ref(CppNames.TypeStruct(_p, parent), RefKind.Type, parent); }
        else if (!info.IsValueType) _sb.Write(" : Il2CppObject");
        _sb.Line();
        _sb.Line("{");
        _sb.Indent();
        _sb.Line("public:");
        bool hasInstanceFields = false;
        var typeDefinition = _p.Meta.Types[typeDef];
        for (int i = 0; i < typeDefinition.FieldCount; i++)
        {
            int fieldIndex = typeDefinition.FieldStart + i;
            ushort attributes = _p.FieldAttributes(fieldIndex);
            if ((attributes & 0x50) != 0) continue;
            var field = _p.Meta.Fields[fieldIndex];
            var fieldType = _p.TypeTable.Get(field.TypeIndex);
            int offset = _p.FieldOffset(typeDef, i);
            if (info.IsValueType && offset >= 0x10) offset -= 0x10;
            _sb.AnchorField(fieldIndex);
            CppNames.WriteType(_sb, _p, fieldType);
            _sb.Write(" ");
            string fieldName = _p.FieldDisplayName(fieldIndex);
            _sb.Ref(CppNames.FieldName(fieldName), RefKind.Field, fieldIndex);
            string rawName = _p.Meta.GetString(field.NameIndex);
            if (!Offsets || typeDefinition.GenericContainerIndex >= 0) offset = -1;
            string comment = fieldName != rawName ? $"was {rawName}" + (offset >= 0 ? $", 0x{offset:X}" : "") : offset >= 0 ? $"0x{offset:X}" : "";
            _sb.Line(comment.Length > 0 ? $";   // {comment}" : ";");
            hasInstanceFields = true;
        }
        if (!hasInstanceFields) _sb.Line("// (no instance fields)");
        _sb.Unindent();
        _sb.Line("};");

        var statics = layout.Statics;
        if (statics.Count > 0)
        {
            _sb.Line();
            _sb.Write("struct ");
            _sb.Ref(CppNames.TypeBase(_p, typeDef) + "_StaticFields", RefKind.Type, typeDef);
            _sb.Line();
            _sb.Line("{");
            _sb.Indent();
            foreach (var staticField in statics.OrderBy(s => s.Offset))
            {
                _sb.AnchorField(staticField.FieldIndex);
                CppNames.WriteType(_sb, _p, staticField.Type);
                _sb.Write(" ");
                string staticName = _p.FieldDisplayName(staticField.FieldIndex);
                _sb.Ref(CppNames.FieldName(staticName), RefKind.Field, staticField.FieldIndex);
                string was = staticName != staticField.Name ? $"was {staticField.Name}" : "";
                string at = Offsets && staticField.Offset >= 0 && typeDefinition.GenericContainerIndex < 0 ? $"offset 0x{staticField.Offset:X}" : "";
                string suffix = string.Join(", ", new[] { was, at }.Where(part => part.Length > 0));
                _sb.Line(suffix.Length > 0 ? $";   // {suffix}" : ";");
            }
            _sb.Unindent();
            _sb.Line("};");
        }

        foreach (int methodIndex in _p.TypeMethods(typeDef))
        {
            var methodInfo = _p.Methods[methodIndex];
            _sb.Line();
            EmitMethod(methodInfo, includeBodies);
        }
    }

    private void EmitEnum(int typeDef, string name)
    {
        var typeDefinition = _p.Meta.Types[typeDef];
        var constants = new Constants(_p);
        var underlyingType = new TypeRef { Code = constants.UnderlyingCode(typeDef) };
        _sb.Write("enum ");
        _sb.Ref(name, RefKind.Type, typeDef);
        if (underlyingType.Code != Et.I4 && CppNames.Primitive(underlyingType.Code) is { } underlying) _sb.Write(" : " + underlying);
        _sb.Line();
        _sb.Line("{");
        _sb.Indent();
        for (int i = 0; i < typeDefinition.FieldCount; i++)
        {
            int fieldIndex = typeDefinition.FieldStart + i;
            if ((_p.FieldAttributes(fieldIndex) & 0x40) == 0) continue;
            _sb.AnchorField(fieldIndex);
            string member = _p.FieldDisplayName(fieldIndex);
            string value = constants.TryFieldDefault(fieldIndex, out var defaultValue) && constants.Read(underlyingType, defaultValue.DataIndex) is { } fieldValue ? Convert.ToString(fieldValue, CultureInfo.InvariantCulture)! : "0";
            _sb.Ref(CppNames.TypeBase(_p, typeDef) + "_" + CppNames.Ident(member), RefKind.Field, fieldIndex);
            _sb.Line($" = {value},");
        }
        _sb.Unindent();
        _sb.Line("};");
    }

    private void EmitMethod(MethodInfo methodInfo, bool includeBodies = true)
    {
        var signature = _m.Sig(methodInfo.Index);
        _sb.AnchorMethod(methodInfo.Index);
        if (Offsets) _sb.Line(methodInfo.Address != 0 ? $"// RVA: 0x{methodInfo.Address - _p.Image.BaseAddr:X}  VA: 0x{methodInfo.Address:X}" : "// RVA: -1 (no native code)");

        if (methodInfo.Name == ".cctor" || signature.Return.Code == Et.Void) _sb.Write("void");
        else CppNames.WriteType(_sb, _p, signature.Return);
        if (signature.Return.ByRef && signature.Return.Code != Et.Void) _sb.Write("*");
        _sb.Write(" ");
        _sb.Ref(CppNames.MethodName(_p, methodInfo), RefKind.Method, methodInfo.Index);
        _sb.Write("(");
        bool first = true;
        void Sep() { if (!first) _sb.Write(", "); first = false; }
        if (!signature.IsStatic)
        {
            Sep();
            CppNames.WriteType(_sb, _p, new TypeRef { Code = _p.Types[signature.DeclaringType].IsValueType ? Et.ValueType : Et.Class, TypeDef = signature.DeclaringType });
            if (_p.Types[signature.DeclaringType].IsValueType) _sb.Write("*");
            _sb.Write(" __this");
        }
        var renames = ParameterRenames?.Invoke(methodInfo.Index);
        foreach (var parameter in signature.Params)
        {
            Sep();
            CppNames.WriteType(_sb, _p, parameter.Type);
            if (parameter.ByRef) _sb.Write("*");
            string shown = renames is not null && renames.TryGetValue(parameter.Name, out var renamed) ? renamed : parameter.Name;
            _sb.Write(" ");
            _sb.Ref(Il2CppLowering.Sanitize(shown), RefKind.Variable, methodInfo.Index, parameter.Name);
        }
        Sep();
        _sb.Write("const RuntimeMethod* method");
        _sb.Write(")");

        if (methodInfo.IsAbstract || methodInfo.Address == 0 || _p.Types[methodInfo.TypeIndex].IsInterface && !methodInfo.IsStatic)
        {
            _sb.Line(";");
            return;
        }
        _sb.Line();
        if (!includeBodies || !_dec.WriteBodyCpp(methodInfo, _sb, renameParameters: ParameterRenames is not null)) _sb.Line("{ }");
    }
}
