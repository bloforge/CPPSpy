namespace CppSpy.Core.Scripting.Emit;

public readonly record struct Fixup(int WordIndex, FixupKind Kind, long Value);
