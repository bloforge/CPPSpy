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

        var methodNames = Names(prog.Methods.Length, i => prog.Methods[i].Address == 0 ? default : (prog.MethodSymbol(prog.Methods[i]), prog.MethodDisplay(prog.Methods[i])));
        var genericNames = Names(prog.GenericMethods.Length, i => prog.GenericMethods[i].Address == 0 ? default : (prog.GenericMethodSymbol(prog.GenericMethods[i]), prog.GenericMethodDisplay(prog.GenericMethods[i])));

        for (int m = 0; m < prog.Methods.Length; m++)
        {
            var method = prog.Methods[m];
            if (method.Address == 0) continue;
            var (symbol, display) = methodNames[m];
            var methodFunction = Ensure(method.Address, symbol);

            if (methodFunction.Il2CppMethod < 0 && methodFunction.Il2CppGeneric < 0)
            {
                methodFunction.AddAlias(methodFunction.Name);
                methodFunction.AddAlias(methodFunction.Demangled);
                methodFunction.Name = symbol;
                methodFunction.Demangled = display;
                methodFunction.Il2CppMethod = method.Index;
            }
            else
            {
                methodFunction.AddAlias(symbol);
                methodFunction.AddAlias(display);
            }
            named++;
        }

        for (int i = 0; i < prog.GenericMethods.Length; i++)
        {
            var genericMethod = prog.GenericMethods[i];
            if (genericMethod.Address == 0) continue;
            var (symbol, display) = genericNames[i];
            var genericFunction = Ensure(genericMethod.Address, symbol);

            if (genericFunction.Il2CppMethod < 0 && genericFunction.Il2CppGeneric < 0)
            {
                genericFunction.AddAlias(genericFunction.Name);
                genericFunction.AddAlias(genericFunction.Demangled);
                genericFunction.Name = symbol;
                genericFunction.Demangled = display;
                genericFunction.Il2CppGeneric = i;
            }
            else
            {
                genericFunction.AddAlias(symbol);
                genericFunction.AddAlias(display);
            }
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

    private static (string Symbol, string Display)[] Names(int count, Func<int, (string Symbol, string Display)> make)
    {
        var names = new (string Symbol, string Display)[count];
        Parallel.For(0, count, i => names[i] = make(i));
        return names;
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
