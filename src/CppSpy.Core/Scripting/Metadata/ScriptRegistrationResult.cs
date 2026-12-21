namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptRegistrationResult(byte[] Metadata, IReadOnlyList<int> TypeIndexes);
