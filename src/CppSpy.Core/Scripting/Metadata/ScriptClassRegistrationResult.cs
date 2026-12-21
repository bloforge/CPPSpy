namespace CppSpy.Core.Scripting.Metadata;

public sealed record ScriptClassRegistrationResult(byte[] Library, byte[] Metadata, int TypeIndex, string ImageName);
