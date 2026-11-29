using System.Diagnostics;
using System.Text;

namespace CppSpy.Core.Analysis;

public interface IDemangler
{
    IReadOnlyList<string?> Demangle(IReadOnlyList<string> names);
}

public sealed class CppFiltDemangler : IDemangler
{
    private readonly string _tool;

    public CppFiltDemangler(string toolPath) => _tool = toolPath;

    public static CppFiltDemangler? TryCreate()
    {
        foreach (var name in new[] { "c++filt", "llvm-cxxfilt", "aarch64-linux-android-c++filt" })
            if (FindOnPath(name) is { } path) return new CppFiltDemangler(path);
        return null;
    }

    public IReadOnlyList<string?> Demangle(IReadOnlyList<string> names)
    {
        var result = new string?[names.Count];
        var indexes = new List<int>();
        for (int i = 0; i < names.Count; i++)
            if (names[i].StartsWith("_Z", StringComparison.Ordinal)) indexes.Add(i);
        if (indexes.Count == 0) return result;

        try
        {
            var startInfo = new ProcessStartInfo(_tool)
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
            };
            using var process = Process.Start(startInfo);
            if (process is null) return result;

            var writer = Task.Run(() =>
            {
                foreach (int i in indexes) process.StandardInput.WriteLine(names[i]);
                process.StandardInput.Close();
            });
            var stderr = process.StandardError.ReadToEndAsync();
            var lines = new List<string>(indexes.Count);
            while (process.StandardOutput.ReadLine() is { } line) lines.Add(line);
            writer.Wait();
            process.WaitForExit();
            stderr.Wait();

            if (lines.Count != indexes.Count) return result;
            for (int k = 0; k < indexes.Count; k++)
                if (lines[k] != names[indexes[k]]) result[indexes[k]] = lines[k];
        }
        catch (Exception exception) when (exception is IOException or System.ComponentModel.Win32Exception or InvalidOperationException or AggregateException)
        {
        }
        return result;
    }

    private static string? FindOnPath(string tool)
    {
        string[] extensions = OperatingSystem.IsWindows() ? new[] { ".exe", ".cmd", "" } : new[] { "" };
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var extension in extensions)
            {
                try
                {
                    string candidate = Path.Combine(directory.Trim('"'), tool + extension);
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException)
                {
                }
            }
        }
        return null;
    }
}

public static class SymbolNaming
{
    public static void ApplyDemangling(BinaryImage image, IDemangler? demangler)
    {
        if (demangler is null) return;

        var names = new List<string>();
        var seen = new HashSet<string>();
        void Consider(string name)
        {
            if (name.StartsWith("_Z", StringComparison.Ordinal) && seen.Add(name)) names.Add(name);
        }
        foreach (var function in image.Functions) Consider(function.Name);
        foreach (var import in image.Imports) Consider(import.Name);
        foreach (var symbol in image.DefinedSymbols) Consider(symbol.Name);
        if (names.Count == 0) return;

        var demangled = demangler.Demangle(names);
        var map = new Dictionary<string, string>();
        for (int i = 0; i < names.Count; i++)
            if (demangled[i] is { } demangledName) map[names[i]] = demangledName;

        foreach (var demangledFunction in image.Functions)
            if (map.TryGetValue(demangledFunction.Name, out var demangledName)) demangledFunction.Demangled = demangledName;
        foreach (var demangledSymbol in image.Imports.Concat(image.DefinedSymbols))
            if (map.TryGetValue(demangledSymbol.Name, out var demangledName)) demangledSymbol.Demangled = demangledName;
    }
}
