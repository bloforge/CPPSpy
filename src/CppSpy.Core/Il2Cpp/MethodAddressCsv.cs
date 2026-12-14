using System.Globalization;
using System.Text;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Il2Cpp;

public static class MethodAddressCsv
{
    private sealed record Row(string Assembly, string Namespace, string Class, string Method, string Parameters, ulong Rva, ulong Address, string Size)
    {
        public string FullName => (Namespace.Length > 0 ? Namespace + "." : "") + Class + "." + Method + Parameters;
    }

    public static string Build(Il2CppProgram program, CancellationToken cancellationToken = default)
    {
        var rows = new List<Row>();
        foreach (var method in program.Methods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (method.Address == 0) continue;
            rows.Add(MakeRow(program, method));
        }

        var builder = new StringBuilder();
        builder.Append(StringLiteralCsv.Row("assembly", "namespace", "class", "method", "parameters", "rva", "address", "size")).Append("\r\n");
        foreach (var row in rows.OrderBy(row => row.Rva).ThenBy(row => row.FullName, StringComparer.Ordinal))
            builder.Append(StringLiteralCsv.Row(
                row.Assembly,
                row.Namespace,
                row.Class,
                row.Method,
                row.Parameters,
                $"0x{row.Rva:X}",
                $"0x{row.Address:X}",
                row.Size)).Append("\r\n");
        return builder.ToString();
    }

    private static Row MakeRow(Il2CppProgram program, MethodInfo method)
    {
        var type = program.Types[method.TypeIndex];
        string assembly = type.ImageIndex >= 0 && type.ImageIndex < program.Images.Length ? program.Images[type.ImageIndex].Name : "";
        string className = program.TypeTable.DefinitionName(method.TypeIndex, full: false, withGenericParams: false);
        string signature = program.Index.MethodSignature(method, withReturn: false);
        int open = signature.IndexOf('(');
        string parameters = open < 0 ? "" : signature[open..];
        return new Row(assembly, type.Namespace, className, program.Names.Method(method.Index), parameters, method.Address - program.Image.BaseAddr, method.Address, Size(program.Image, method.Address));
    }

    private static string Size(BinaryImage image, ulong address)
    {
        if (image.FunctionAt(address) is not { } function || function.Addr != address || function.Size == 0) return "";
        return function.Size.ToString(CultureInfo.InvariantCulture);
    }
}
