using CppSpy.Core;

namespace CppSpy.App.Documents;

public sealed record ScriptEdit(string Key, string Title, string Prompt, Func<Task<Result<string>>> Load, Func<string, string, Task<Result<string>>> Apply, Func<Task<Result<string>>>? Recover = null);
