using CppSpy.Core;

namespace CppSpy.App.Documents;

public sealed record ScriptEdit(string Key, string Title, string Prompt, Func<Task<Result<string>>> Load, Func<string, Result<string>> Apply);
