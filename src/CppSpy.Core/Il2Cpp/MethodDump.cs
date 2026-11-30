using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static class MethodDump
{
    private sealed record Row(ulong Address, string Size, int Callers, bool Shared, string Signature);

    public static string Create(Il2CppProgram program, XRefIndex xRefs)
    {
        var sharedCounts = CountAddresses(program);
        var rows = program.Methods
            .Select(method => MakeRow(program, xRefs, method, sharedCounts))
            .OrderBy(row => row.Address)
            .ThenBy(row => row.Signature, StringComparer.Ordinal);

        var builder = new StringBuilder();
        builder.Append("address\tsize\tcallers\tshared\tsignature\n");
        foreach (var row in rows)
            builder.Append($"0x{row.Address:X}\t{row.Size}\t{row.Callers}\t{(row.Shared ? "yes" : "no")}\t{row.Signature}\n");
        return builder.ToString();
    }

    private static Dictionary<ulong, int> CountAddresses(Il2CppProgram program)
    {
        var counts = new Dictionary<ulong, int>();
        foreach (var method in program.Methods)
        {
            if (method.Address == 0) continue;
            counts[method.Address] = counts.GetValueOrDefault(method.Address) + 1;
        }
        return counts;
    }

    private static Row MakeRow(Il2CppProgram program, XRefIndex xRefs, MethodInfo method, Dictionary<ulong, int> sharedCounts)
    {
        string signature = Signature(program, method);
        if (method.Address == 0) return new Row(0, "", 0, false, signature);
        bool shared = sharedCounts.GetValueOrDefault(method.Address) > 1;
        return new Row(method.Address, Size(program.Image, method.Address), Callers(xRefs, method.Address), shared, signature);
    }

    private static string Size(BinaryImage image, ulong address)
    {
        if (image.FunctionAt(address) is not { } function || function.Addr != address || function.Size == 0) return "";
        return function.Size.ToString();
    }

    private static int Callers(XRefIndex xRefs, ulong address) =>
        xRefs.To(address).Count(xRef => xRef.Kind == XRefKind.Call);

    private static string Signature(Il2CppProgram program, MethodInfo method)
    {
        string name = program.Index.TypeFullName(method.TypeIndex) + "." + program.Index.MethodSignature(method, withReturn: false);
        if (method.IsConstructor) return name;
        return program.TypeTable.Name(method.Def.ReturnType) + " " + name;
    }
}
