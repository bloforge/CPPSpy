namespace CppSpy.Core.Scripting.Emit;

internal sealed record EmitPass(uint[] Words, IReadOnlyList<Fixup> Fixups, int FrameSize, int RequiredOutgoing, IReadOnlyList<ulong> Slots);
