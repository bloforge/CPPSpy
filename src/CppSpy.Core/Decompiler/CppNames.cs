using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static class CppNames
{
    public static string Ident(string text)
    {
        if (text.Length == 0) return "_";
        var builder = new StringBuilder(text.Length);
        foreach (char character in text) builder.Append(char.IsLetterOrDigit(character) || character == '_' ? character : '_');
        if (char.IsDigit(builder[0])) builder.Insert(0, '_');
        return builder.ToString();
    }

    public static string TypeBase(Il2CppProgram program, int typeDef)
    {
        var chain = program.TypeTable.Chain(typeDef);
        var builder = new StringBuilder();
        string namespaceName = program.Types[chain[0].TypeDef].Namespace;
        if (namespaceName.Length > 0) builder.Append(Ident(namespaceName)).Append('_');
        for (int i = 0; i < chain.Count; i++)
        {
            if (i > 0) builder.Append('_');
            builder.Append(Ident(chain[i].Name));
            if (chain[i].OwnCount > 0) builder.Append('_').Append(chain[i].OwnCount);
        }
        return builder.ToString();
    }

    public static string TypeStruct(Il2CppProgram program, int typeDef) => TypeBase(program, typeDef) + "_t";

    public static string MethodName(Il2CppProgram program, MethodInfo method)
    {
        string type = TypeBase(program, method.TypeIndex);
        string name = method.Name == ".ctor" ? "_ctor" : method.Name == ".cctor" ? "_cctor" : Ident(method.Name);
        return $"{type}_{name}_m{method.Index}";
    }

    public static string FieldName(string name) => "___" + Ident(name);

    public static string? Primitive(byte code) => code switch
    {
        Et.Void => "void",
        Et.Boolean => "bool",
        Et.Char => "Il2CppChar",
        Et.I1 => "int8_t",
        Et.U1 => "uint8_t",
        Et.I2 => "int16_t",
        Et.U2 => "uint16_t",
        Et.I4 => "int32_t",
        Et.U4 => "uint32_t",
        Et.I8 => "int64_t",
        Et.U8 => "uint64_t",
        Et.R4 => "float",
        Et.R8 => "double",
        Et.I => "intptr_t",
        Et.U => "uintptr_t",
        _ => null,
    };

    public static void WriteType(SourceBuilder builder, Il2CppProgram program, TypeRef type, bool pointerForClasses = true)
    {
        if (Primitive(type.Code) is { } primitive) { builder.Write(primitive); return; }
        switch (type.Code)
        {
            case Et.String: builder.Write(pointerForClasses ? "String_t*" : "String_t"); return;
            case Et.Object: builder.Write(pointerForClasses ? "RuntimeObject*" : "RuntimeObject"); return;
            case Et.SzArray or Et.Array when type.Element is { } elementType:
                WriteElementName(builder, program, elementType);
                builder.Write(pointerForClasses ? "U5BU5D_t*" : "U5BU5D_t");
                return;
            case Et.Ptr when type.Element is { } pointeeType: WriteType(builder, program, pointeeType); builder.Write("*"); return;
            case Et.ValueType or Et.GenericInst when type.IsValueType && type.TypeDef >= 0:
                if (pointerForClasses && program.Types[type.TypeDef].IsEnum) { builder.Write(Primitive(new Constants(program).UnderlyingCode(type.TypeDef)) ?? "int32_t"); return; }
                builder.Ref(TypeStruct(program, type.TypeDef), RefKind.Type, type.TypeDef);
                return;
            case Et.Class or Et.GenericInst when type.TypeDef >= 0:
                builder.Ref(TypeStruct(program, type.TypeDef), RefKind.Type, type.TypeDef);
                if (pointerForClasses) builder.Write("*");
                return;
            default: builder.Write("void*"); return;
        }
    }

    private static void WriteElementName(SourceBuilder builder, Il2CppProgram program, TypeRef elementType)
    {
        if (ElementName(elementType.Code) is { } name) { builder.Write(name); return; }
        if (elementType.TypeDef >= 0) { builder.Ref(TypeBase(program, elementType.TypeDef), RefKind.Type, elementType.TypeDef); return; }
        builder.Write("Object");
    }

    internal static string? ElementName(byte code) => code switch
    {
        Et.Boolean => "Boolean",
        Et.Char => "Char",
        Et.I1 => "SByte",
        Et.U1 => "Byte",
        Et.I2 => "Int16",
        Et.U2 => "UInt16",
        Et.I4 => "Int32",
        Et.U4 => "UInt32",
        Et.I8 => "Int64",
        Et.U8 => "UInt64",
        Et.R4 => "Single",
        Et.R8 => "Double",
        Et.I => "IntPtr",
        Et.U => "UIntPtr",
        Et.String => "String",
        Et.Object => "Object",
        _ => null,
    };
}
