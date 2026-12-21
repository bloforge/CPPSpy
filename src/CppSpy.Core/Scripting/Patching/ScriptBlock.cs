using System.Buffers.Binary;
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
    private const int Align = 16;
    private const int VeneerBytes = 16;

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
        var (addresses, end) = Layout(methods, hook, code + (ulong)Round(wrapper.Value!.Length));
        var veneers = Veneers(methods, addresses, end);
        ulong last = veneers.Count == 0 ? end : veneers.Values.Max() + VeneerBytes;
        if (last - block > Size) return Result<ScriptBuild>.Fail($"script is too large ({last - code} bytes, limit {Size - CodeOffset})");

        var bytes = new byte[Size];
        trampoline.Value.CopyTo(bytes, 0);
        wrapper.Value.CopyTo(bytes, CodeOffset);
        for (int i = 0; i < methods.Count; i++)
            for (int w = 0; w < methods[i].Words.Length; w++)
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan((int)(addresses[i] - block) + w * 4), methods[i].Words[w]);
        for (int i = 0; i < methods.Count; i++)
            foreach (var fixup in methods[i].Fixups)
            {
                var patched = Patch(bytes, block, addresses, methods, fixup, veneers, i);
                if (!patched.IsOk) return Result<ScriptBuild>.Fail(patched.Error!);
            }
        foreach (var (target, at) in veneers) HookCave.AbsoluteJump(target, link: false).CopyTo(bytes, (int)(at - block));
        return Result<ScriptBuild>.Ok(new ScriptBuild(HookCave.AbsoluteJump(code, link: false), bytes));
    }

    private static Result<byte[]> Wrapper(HookMode mode, ulong code, ulong block)
    {
        string? text = ScriptShape.Wrapper(mode);
        if (text is null) return Result<byte[]>.Ok(Array.Empty<byte>());
        var probe = Arm64Body.Assemble(ScriptShape.Fill(text, code, block), code);
        if (!probe.IsOk) return probe;
        return Arm64Body.Assemble(ScriptShape.Fill(text, code + (ulong)Round(probe.Value!.Length), block), code);
    }

    private static (ulong[] Addresses, ulong End) Layout(IReadOnlyList<ScriptCode> methods, int hook, ulong start)
    {
        var addresses = new ulong[methods.Count];
        ulong cursor = start;
        addresses[hook] = cursor;
        cursor += (ulong)Round(methods[hook].Words.Length * 4);
        for (int i = 0; i < methods.Count; i++)
        {
            if (i == hook) continue;
            addresses[i] = cursor;
            cursor += (ulong)Round(methods[i].Words.Length * 4);
        }
        return (addresses, cursor);
    }

    private static Dictionary<ulong, ulong> Veneers(IReadOnlyList<ScriptCode> methods, ulong[] addresses, ulong start)
    {
        var targets = new List<ulong>();
        for (int i = 0; i < methods.Count; i++)
            foreach (var fixup in methods[i].Fixups)
            {
                ulong site = addresses[i] + 4UL * (ulong)fixup.WordIndex;
                if (fixup.Kind == FixupKind.Call && !FixupEncoder.InBranchRange(site, (ulong)fixup.Value) && !targets.Contains((ulong)fixup.Value)) targets.Add((ulong)fixup.Value);
            }
        var veneers = new Dictionary<ulong, ulong>();
        ulong at = start;
        foreach (var target in targets)
        {
            veneers[target] = at;
            at += VeneerBytes;
        }
        return veneers;
    }

    private static Result<bool> Patch(byte[] bytes, ulong block, ulong[] addresses, IReadOnlyList<ScriptCode> methods, Fixup fixup, Dictionary<ulong, ulong> veneers, int method)
    {
        if (fixup.WordIndex < 0 || fixup.WordIndex >= methods[method].Words.Length) return Result<bool>.Fail("fixup is outside its method");
        ulong site = addresses[method] + 4UL * (ulong)fixup.WordIndex;
        var target = Target(fixup, site, block, addresses, methods.Count, veneers);
        if (!target.IsOk) return Result<bool>.Fail(target.Error!);
        int offset = (int)(site - block);
        var result = FixupEncoder.Encode(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)), fixup.Kind, site, target.Value);
        if (!result.IsOk) return Result<bool>.Fail(result.Error!);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), result.Value);
        return Result<bool>.Ok(true);
    }

    private static Result<ulong> Target(Fixup fixup, ulong site, ulong block, ulong[] addresses, int count, Dictionary<ulong, ulong> veneers) => fixup.Kind switch
    {
        FixupKind.CallOriginal => Result<ulong>.Ok(block),
        FixupKind.CallScript when fixup.Value >= 0 && fixup.Value < count => Result<ulong>.Ok(addresses[fixup.Value]),
        FixupKind.CallScript => Result<ulong>.Fail("script call names a method that is not in the script"),
        FixupKind.Call when !FixupEncoder.InBranchRange(site, (ulong)fixup.Value) => Result<ulong>.Ok(veneers[(ulong)fixup.Value]),
        _ => Result<ulong>.Ok((ulong)fixup.Value),
    };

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

    private static int Round(int bytes) => (bytes + Align - 1) / Align * Align;
}
