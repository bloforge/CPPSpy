using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;

namespace CppSpy.Core.Scripting;

public sealed class ScriptGlobals
{
    private readonly StringBuilder _out;

    public ScriptGlobals(BinaryImage image, StringBuilder output)
    {
        Image = image;
        _out = output;
    }

    public BinaryImage Image { get; }

    public void Print(object? value) => _out.AppendLine(value?.ToString() ?? "null");

    public Function? Fn(string name) =>
        Image.Functions.FirstOrDefault(f => f.Name == name || f.DisplayName == name);

    public Function? Fn(ulong address) => Image.FunctionAt(address);

    public IReadOnlyList<Instruction> Disasm(Function function) => Arm64Disassembler.Disassemble(Image, function).Unwrap();

    public IReadOnlyList<XRef> XRefsTo(ulong address) => Image.XRefs.To(address);

    public string Pseudo(Function function)
    {
        Arm64Disassembler.Disassemble(Image, function);
        return Decompiler.PseudoC.Generate(Image, function);
    }

    public IEnumerable<DetectedString> FindStrings(string text) =>
        Image.Strings.Where(s => s.Text.Contains(text, StringComparison.OrdinalIgnoreCase));
}

public sealed record ScriptResult(string Output, string? Error);

public sealed class ScriptEngine
{
    private readonly StringBuilder _output = new();
    private readonly ScriptGlobals _globals;
    private readonly ScriptOptions _options;
    private ScriptState<object>? _state;

    public ScriptEngine(BinaryImage image)
    {
        _globals = new ScriptGlobals(image, _output);
        _options = ScriptOptions.Default
            .AddReferences(typeof(BinaryImage).Assembly, typeof(Enumerable).Assembly)
            .AddImports("System", "System.Linq", "System.Collections.Generic", "System.Text",
                        "CppSpy.Core", "CppSpy.Core.Analysis", "CppSpy.Core.Arch");
    }

    public async Task<ScriptResult> ExecuteAsync(string code, CancellationToken cancellationToken = default)
    {
        _output.Clear();
        try
        {
            _state = _state is null
                ? await CSharpScript.RunAsync(code, _options, _globals, typeof(ScriptGlobals), cancellationToken)
                : await _state.ContinueWithAsync(code, _options, cancellationToken);

            if (_state.ReturnValue is { } returnValue) _output.AppendLine(Format(returnValue));
            return new ScriptResult(_output.ToString(), null);
        }
        catch (CompilationErrorException compilationError)
        {
            return new ScriptResult(_output.ToString(), string.Join(Environment.NewLine, compilationError.Diagnostics));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new ScriptResult(_output.ToString(), exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static string Format(object item) => item switch
    {
        string text => text,
        System.Collections.IEnumerable items => string.Join(Environment.NewLine, items.Cast<object?>().Take(200).Select(x => x?.ToString())),
        _ => item.ToString() ?? "",
    };
}
