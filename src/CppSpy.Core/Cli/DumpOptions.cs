namespace CppSpy.Core.Cli;

public sealed record DumpOptions(string Input, string? Metadata, string Output, IReadOnlyList<string> Formats, bool Force);
