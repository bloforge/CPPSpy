namespace CppSpy.Core.Il2Cpp;

public sealed record FieldLockPatch(ulong Address, byte[] Bytes, bool IsWrite);
