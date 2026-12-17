namespace CppSpy.Core.Analysis;

public sealed record CustomHook(int Slot, ulong Method, string Name, string Text, byte[] Original, bool Replace = false);
