namespace CppSpy.Core.Cli;

public sealed record CliRequest(CliMode Mode, DumpOptions? Dump = null);
