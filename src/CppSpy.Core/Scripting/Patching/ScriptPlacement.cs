using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;

namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptPlacement
{
    public const int Align = 16;
    public const int VeneerBytes = 16;

    public static (ulong[] Addresses, ulong End) Layout(IReadOnlyList<ScriptCode> methods, ulong start, int first = -1)
    {
        var addresses = new ulong[methods.Count];
        ulong cursor = start;
        if (first >= 0)
        {
            addresses[first] = cursor;
            cursor += (ulong)Round(methods[first].Words.Length * 4);
        }
        for (int i = 0; i < methods.Count; i++)
        {
            if (i == first) continue;
            addresses[i] = cursor;
            cursor += (ulong)Round(methods[i].Words.Length * 4);
        }
        return (addresses, cursor);
    }

    public static ulong Size(IReadOnlyList<ScriptCode> methods)
    {
        var (_, end) = Layout(methods, 0);
        int calls = methods.Sum(method => method.Fixups.Count(fixup => fixup.Kind == FixupKind.Call));
        return end + (ulong)calls * VeneerBytes;
    }

    public static Dictionary<ulong, ulong> Veneers(IReadOnlyList<ScriptCode> methods, ulong[] addresses, ulong start)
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

    public static Result<bool> Write(byte[] bytes, ulong origin, IReadOnlyList<ScriptCode> methods, ulong[] addresses, ulong end, ulong callOriginal)
    {
        var veneers = Veneers(methods, addresses, end);
        for (int i = 0; i < methods.Count; i++)
            for (int w = 0; w < methods[i].Words.Length; w++)
                BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan((int)(addresses[i] - origin) + w * 4), methods[i].Words[w]);
        for (int i = 0; i < methods.Count; i++)
            foreach (var fixup in methods[i].Fixups)
            {
                var patched = Patch(bytes, origin, addresses, methods, fixup, veneers, i, callOriginal);
                if (!patched.IsOk) return patched;
            }
        foreach (var (target, at) in veneers) HookCave.AbsoluteJump(target, link: false).CopyTo(bytes, (int)(at - origin));
        return Result<bool>.Ok(true);
    }

    private static Result<bool> Patch(byte[] bytes, ulong origin, ulong[] addresses, IReadOnlyList<ScriptCode> methods, Fixup fixup, Dictionary<ulong, ulong> veneers, int method, ulong callOriginal)
    {
        if (fixup.WordIndex < 0 || fixup.WordIndex >= methods[method].Words.Length) return Result<bool>.Fail("fixup is outside its method");
        ulong site = addresses[method] + 4UL * (ulong)fixup.WordIndex;
        var target = Target(fixup, site, addresses, methods.Count, veneers, callOriginal);
        if (!target.IsOk) return Result<bool>.Fail(target.Error!);
        int offset = (int)(site - origin);
        var result = FixupEncoder.Encode(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset)), fixup.Kind, site, target.Value);
        if (!result.IsOk) return Result<bool>.Fail(result.Error!);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), result.Value);
        return Result<bool>.Ok(true);
    }

    private static Result<ulong> Target(Fixup fixup, ulong site, ulong[] addresses, int count, Dictionary<ulong, ulong> veneers, ulong callOriginal) => fixup.Kind switch
    {
        FixupKind.CallOriginal => Result<ulong>.Ok(callOriginal),
        FixupKind.CallScript when fixup.Value >= 0 && fixup.Value < count => Result<ulong>.Ok(addresses[fixup.Value]),
        FixupKind.CallScript => Result<ulong>.Fail("script call names a method that is not in the script"),
        FixupKind.Call when !FixupEncoder.InBranchRange(site, (ulong)fixup.Value) => Result<ulong>.Ok(veneers[(ulong)fixup.Value]),
        _ => Result<ulong>.Ok((ulong)fixup.Value),
    };

    public static int Round(int bytes) => (bytes + Align - 1) / Align * Align;

}
