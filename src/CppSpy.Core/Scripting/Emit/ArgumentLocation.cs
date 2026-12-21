namespace CppSpy.Core.Scripting.Emit;

internal readonly record struct ArgumentLocation(bool Stack, int Index, Scalar Type, ValueShape? Shape = null);
