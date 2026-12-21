using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;

namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptBlock
{
    public const int Slots = 16;
    public const ulong Size = Slots * HookCave.SlotSize;
    public const int CodeOffset = 0x100;
    public const int DataSlotBytes = 0x100;
    public const int DataRegion = Slots * DataSlotBytes;

    public static Result<ScriptBuild> Build(BinaryImage image, int slot, ulong method, byte[] original, IReadOnlyList<ScriptCode> methods, IReadOnlyList<HookMode?> modes)
    {
        if (ArchGate.Refusal(image, "scripts") is { } refusal) return Result<ScriptBuild>.Fail(refusal);
        if (methods.Count != modes.Count) return Result<ScriptBuild>.Fail("script methods and their modes do not match");
        int hook = HookIndex(modes);
        if (hook < 0) return Result<ScriptBuild>.Fail(modes.Any(mode => mode is not null) ? "the script changes more than one method" : "the script has no hook method");
        var mode = modes[hook]!.Value;

        ulong block = HookCave.SlotAddress(image, slot);
        var trampoline = HookCave.Relocate(original, method, block);
        if (!trampoline.IsOk) return Result<ScriptBuild>.Fail(trampoline.Error!);
        if (trampoline.Value!.Length > CodeOffset) return Result<ScriptBuild>.Fail("the first instructions of this method are too large to move");

        ulong code = block + CodeOffset;
        var wrapper = Wrapper(mode, code, block);
        if (!wrapper.IsOk) return Result<ScriptBuild>.Fail(wrapper.Error!);
        var (addresses, end) = ScriptPlacement.Layout(methods, code + (ulong)ScriptPlacement.Round(wrapper.Value!.Length), hook);
        var veneers = ScriptPlacement.Veneers(methods, addresses, end);
        ulong last = veneers.Count == 0 ? end : veneers.Values.Max() + ScriptPlacement.VeneerBytes;
        if (last - block > Size) return Result<ScriptBuild>.Fail($"script is too large ({last - code} bytes, limit {Size - CodeOffset})");

        var bytes = new byte[Size];
        trampoline.Value.CopyTo(bytes, 0);
        wrapper.Value.CopyTo(bytes, CodeOffset);
        var written = ScriptPlacement.Write(bytes, block, methods, addresses, end, block);
        if (!written.IsOk) return Result<ScriptBuild>.Fail(written.Error!);
        return Result<ScriptBuild>.Ok(new ScriptBuild(HookCave.AbsoluteJump(code, link: false), bytes));
    }

    private static Result<byte[]> Wrapper(HookMode mode, ulong code, ulong block)
    {
        string? text = ScriptShape.Wrapper(mode);
        if (text is null) return Result<byte[]>.Ok(Array.Empty<byte>());
        var probe = Arm64Body.Assemble(ScriptShape.Fill(text, code, block), code);
        if (!probe.IsOk) return probe;
        return Arm64Body.Assemble(ScriptShape.Fill(text, code + (ulong)ScriptPlacement.Round(probe.Value!.Length), block), code);
    }

    private static int HookIndex(IReadOnlyList<HookMode?> modes)
    {
        int found = -1;
        for (int i = 0; i < modes.Count; i++)
        {
            if (modes[i] is null) continue;
            if (found >= 0) return -1;
            found = i;
        }
        return found;
    }
}
