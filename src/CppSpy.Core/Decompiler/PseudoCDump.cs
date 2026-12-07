using CppSpy.Core.Arch;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Decompiler;

public static class PseudoCDump
{
    private const int ReportEvery = 500;

    public static List<Function> Targets(BinaryImage image)
    {
        ArchGate.Require(image, "pseudocode dump");
        return image.Functions
            .Where(function => !function.IsPlt && function.Size > 0)
            .OrderBy(function => function.Addr)
            .ToList();
    }

    public static void Write(BinaryImage image, IReadOnlyList<Function> functions, TextWriter writer,
                             IProgress<string>? progress, CancellationToken cancellationToken)
    {
        ArchGate.Require(image, "pseudocode dump");
        writer.Write(PseudoC.Banner + "\n\n");
        for (int done = 0; done < functions.Count; done++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var function = functions[done];
            writer.Write($"// 0x{function.Addr:X} {function.DisplayName}\n{Generate(image, function)}\n\n");
            if ((done + 1) % ReportEvery == 0) progress?.Report($"decompiling functions: {done + 1:N0} of {functions.Count:N0}");
        }
    }

    private static string Generate(BinaryImage image, Function function)
    {
        var working = function.IsDisassembled ? function : Copy(function);
        try
        {
            if (!working.IsDisassembled && Analyzer.Prepare(image, working) is { IsOk: false } failed) return "// " + failed.Error;
            string text = PseudoC.Generate(image, working);
            return text.StartsWith(PseudoC.Banner, StringComparison.Ordinal) ? text[PseudoC.Banner.Length..].TrimStart('\r', '\n') : text;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException
                                          or IndexOutOfRangeException or NullReferenceException)
        {
            return "// " + exception.Message;
        }
    }

    private static Function Copy(Function function) => new()
    {
        Addr = function.Addr,
        Size = function.Size,
        Name = function.Name,
        Demangled = function.Demangled,
        UserName = function.UserName,
        Note = function.Note,
    };
}
