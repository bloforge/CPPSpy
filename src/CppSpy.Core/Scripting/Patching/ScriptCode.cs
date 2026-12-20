using CppSpy.Core.Scripting.Emit;

namespace CppSpy.Core.Scripting.Patching;

internal sealed record ScriptCode(uint[] Words, IReadOnlyList<Fixup> Fixups);
