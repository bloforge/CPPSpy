using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Metadata;

public static class ScriptRemoval
{
    public static Result<ScriptRemovalPlan> Plan(BinaryImage image, Il2CppProgram program, int typeIndex, IReadOnlySet<string>? names, Func<ulong, int, bool>? isPatched = null)
    {
        if (typeIndex < 0 || typeIndex >= program.Types.Length) return Result<ScriptRemovalPlan>.Fail("class is outside the type table");
        var writes = new List<(ulong Address, byte[] Bytes)>();
        var stopped = new SortedSet<string>(StringComparer.Ordinal);
        var skipped = new SortedSet<string>(StringComparer.Ordinal);
        foreach (int index in program.TypeMethods(typeIndex))
        {
            var method = program.Methods[index];
            if (!Selects(method.Name, method.IsConstructor, names)) continue;
            var code = HookBuilder.DefaultReturn(program, method);
            if (!HookBuilder.IsStubbable(method) || SharedCount(program, method) != 1 || !code.IsOk)
            {
                skipped.Add(method.Name);
                continue;
            }
            if (!FitsBody(image, method, code.Value!.Length) || isPatched?.Invoke(method.Address, code.Value!.Length) == true)
            {
                skipped.Add(method.Name);
                continue;
            }
            writes.Add((method.Address, code.Value!));
            stopped.Add(method.Name);
        }
        string name = program.Types[typeIndex].Name;
        if (writes.Count == 0) return Result<ScriptRemovalPlan>.Fail($"nothing to disable in {name}");
        return Result<ScriptRemovalPlan>.Ok(new ScriptRemovalPlan(name, stopped.ToList(), writes, skipped.ToList()));
    }

    internal static bool Selects(string name, bool isConstructor, IReadOnlySet<string>? names) =>
        !isConstructor && (names is null || names.Contains(name));

    private static int SharedCount(Il2CppProgram program, MethodInfo method) =>
        program.MethodsByAddress.TryGetValue(method.Address, out var list) ? list.Count : 1;

    private static bool FitsBody(BinaryImage image, MethodInfo method, int length) =>
        image.FunctionAt(method.Address) is not { } function || function.Addr != method.Address || function.Size == 0 || function.Size >= (ulong)length;
}
