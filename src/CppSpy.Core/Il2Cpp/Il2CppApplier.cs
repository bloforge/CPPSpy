using System.Text;

namespace CppSpy.Core.Il2Cpp;

public sealed record ApplyStats(int MethodsNamed, int GenericsNamed, int FunctionsCreated);

public static class Il2CppApplier
{
    public static ApplyStats Apply(BinaryImage image, Il2CppProgram prog)
    {
        var byAddress = new Dictionary<ulong, Function>(image.Functions.Count);
        foreach (var function in image.Functions) byAddress.TryAdd(function.Addr, function);

        int named = 0, generics = 0, created = 0;
        var added = new List<Function>();

        Function Ensure(ulong address, string name)
        {
            if (byAddress.TryGetValue(address, out var f)) return f;
            f = new Function { Addr = address, Name = name };
            byAddress[address] = f;
            added.Add(f);
            created++;
            return f;
        }

        foreach (var method in prog.Methods)
        {
            if (method.Address == 0) continue;
            var methodFunction = Ensure(method.Address, "");
            methodFunction.Name = prog.MethodSymbol(method);
            methodFunction.Demangled = prog.MethodDisplay(method);
            methodFunction.Il2CppMethod = method.Index;
            named++;
        }

        for (int i = 0; i < prog.GenericMethods.Length; i++)
        {
            var genericMethod = prog.GenericMethods[i];
            if (genericMethod.Address == 0) continue;
            if (byAddress.TryGetValue(genericMethod.Address, out var existing) && existing.Il2CppMethod >= 0) continue;
            var genericFunction = Ensure(genericMethod.Address, "");
            if (genericFunction.Il2CppGeneric >= 0) continue;
            genericFunction.Name = prog.GenericMethodSymbol(genericMethod);
            genericFunction.Demangled = prog.GenericMethodDisplay(genericMethod);
            genericFunction.Il2CppGeneric = i;
            generics++;
        }

        if (added.Count > 0)
        {
            var allFunctions = new List<Function>(image.Functions.Count + added.Count);
            allFunctions.AddRange(image.Functions);
            allFunctions.AddRange(added);
            allFunctions.Sort((a, b) => a.Addr.CompareTo(b.Addr));

            for (int i = 0; i < allFunctions.Count; i++)
            {
                if (allFunctions[i].Size != 0) continue;
                var section = image.SectionAt(allFunctions[i].Addr);
                ulong limit = section is null ? allFunctions[i].Addr + 4 : section.Addr + section.Size;
                if (i + 1 < allFunctions.Count && allFunctions[i + 1].Addr < limit) limit = allFunctions[i + 1].Addr;
                allFunctions[i].Size = limit - allFunctions[i].Addr;
            }
            image.Functions = allFunctions;
        }

        image.Il2Cpp = prog;
        image.Labeler = prog.DescribeUsage;
        return new ApplyStats(named, generics, created);
    }

    public static string GenericMethodSymbol(this Il2CppProgram program, GenericMethodInfo genericMethod)
    {
        var method = program.Methods[genericMethod.MethodDefIndex];
        var type = program.Types[method.TypeIndex];
        var builder = new StringBuilder();
        if (type.Namespace.Length > 0) builder.Append(type.Namespace).Append('.');
        builder.Append(program.TypeTable.DefinitionName(method.TypeIndex, full: false, withGenericParams: false));
        if (genericMethod.ClassArgs.Length > 0) builder.Append('<').Append(string.Join(", ", genericMethod.ClassArgs.Select(a => program.TypeTable.Name(a)))).Append('>');
        builder.Append("$$").Append(method.Name);
        if (genericMethod.MethodArgs.Length > 0) builder.Append('<').Append(string.Join(", ", genericMethod.MethodArgs.Select(a => program.TypeTable.Name(a)))).Append('>');
        return builder.ToString();
    }
}
