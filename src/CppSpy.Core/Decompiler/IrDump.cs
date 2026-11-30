using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static class IrDump
{
    private const int ReportEvery = 500;

    public static List<int> MethodsWithCode(Il2CppProgram program) =>
        program.Methods
            .Where(method => method.Address != 0)
            .OrderBy(method => method.Address)
            .ThenBy(method => method.Index)
            .Select(method => method.Index)
            .ToList();

    public static void Write(MethodDecompiler decompiler, Il2CppProgram program, TextWriter writer,
                             IProgress<string>? progress, CancellationToken cancellationToken) =>
        Write(decompiler, program, MethodsWithCode(program), writer, progress, cancellationToken);

    public static void Write(MethodDecompiler decompiler, Il2CppProgram program, IEnumerable<int> methodIndexes, TextWriter writer,
                             IProgress<string>? progress, CancellationToken cancellationToken)
    {
        var indexes = methodIndexes as IReadOnlyList<int> ?? methodIndexes.ToList();
        for (int done = 0; done < indexes.Count; done++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var method = program.Methods[indexes[done]];
            writer.Write($"{MethodDump.Signature(program, method)}\n{Lift(decompiler, method.Index)}\n\n");
            if ((done + 1) % ReportEvery == 0) progress?.Report($"lifting methods: {done + 1} of {indexes.Count}");
        }
    }

    private static string Lift(MethodDecompiler decompiler, int methodIndex)
    {
        try
        {
            string text = decompiler.DumpIr(methodIndex).TrimEnd();
            return text.Length > 0 ? text : "// empty ir";
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException
                                          or IndexOutOfRangeException or NullReferenceException)
        {
            return "// " + exception.Message;
        }
    }
}
