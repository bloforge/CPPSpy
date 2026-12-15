namespace CppSpy.Core.Analysis;

public sealed record ComplexityRow(ulong Addr, string Name, ulong Size, int Instructions, int Blocks, int Complexity, int Loops, int Callers, int Callees, bool Managed);
