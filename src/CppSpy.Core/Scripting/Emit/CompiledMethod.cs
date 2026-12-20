using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Scripting.Emit;

public sealed record CompiledMethod(MethodTarget Target, uint[] Words, IReadOnlyList<Fixup> Fixups, int FrameSize);
