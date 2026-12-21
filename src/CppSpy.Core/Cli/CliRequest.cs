namespace CppSpy.Core.Cli;

public sealed record CliRequest(CliMode Mode, DumpOptions? Dump = null, InfoOptions? Info = null, FindOptions? Find = null, RunScriptOptions? RunScript = null, SaveApkOptions? SaveApk = null, CompileScriptOptions? CompileScript = null);
