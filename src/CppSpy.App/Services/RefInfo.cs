using System.Text;
using CppSpy.Core;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Services;

public static class RefInfo
{
    public static string? Describe(Workspace workspace, CodeRef reference)
    {
        var program = workspace.Il2Cpp;
        if (program is null) return null;
        try
        {
            switch (reference.Kind)
            {
                case RefKind.Type when reference.Id >= 0 && reference.Id < program.Types.Length:
                    {
                        var type = program.Types[reference.Id];
                        var image = type.ImageIndex >= 0 ? program.Images[type.ImageIndex].Name : "";
                        return $"{program.Index.KindOf(reference.Id).ToString().ToLowerInvariant()} {program.TypeName(reference.Id)}\n{image}  ·  {type.Def.MethodCount} methods, {type.Def.FieldCount} fields\nCtrl+click to open";
                    }
                case RefKind.Method or RefKind.GenericMethod when reference.Id >= 0 && reference.Id < program.Methods.Length:
                    {
                        var method = program.Methods[reference.Id];
                        var builder = new StringBuilder();
                        builder.Append(program.Index.MethodSignature(method)).Append('\n').Append(program.TypeName(method.TypeIndex));
                        if (method.Address != 0) builder.Append($"\nVA 0x{method.Address:X}");
                        else builder.Append("\n(no native code: abstract or shared)");
                        return builder.ToString();
                    }
                case RefKind.Field when reference.Id >= 0 && reference.Id < program.Meta.Fields.Length:
                    {
                        var field = program.Meta.Fields[reference.Id];
                        int owner = program.Index.FieldOwner(reference.Id);
                        string offset = "";
                        if (owner >= 0)
                        {
                            int index = reference.Id - program.Meta.Types[owner].FieldStart;
                            int fieldOffset = program.FieldOffset(owner, index);
                            if (fieldOffset >= 0 && (program.FieldAttributes(reference.Id) & 0x50) == 0) offset = $"  ·  offset 0x{fieldOffset:X}";
                        }
                        return $"{program.TypeTable.Name(field.TypeIndex)} {program.Meta.GetString(field.NameIndex)}{offset}";
                    }
            }
        }
        catch (ArgumentOutOfRangeException) { }
        return null;
    }
}
