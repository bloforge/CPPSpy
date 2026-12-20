using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Patching;

public sealed record ScriptRecord(int HookId, int Slot, ulong Method, string Name, string Source, HookMode Mode, byte[] Original);
