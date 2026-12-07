namespace CppSpy.Core.Analysis;

public sealed record AntiCheatScan(IReadOnlyList<AntiCheatFinding> Findings, IReadOnlyList<int> MachineCodeMethods);
