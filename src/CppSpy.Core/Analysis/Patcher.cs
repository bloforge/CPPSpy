using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class Patcher
{
    public static Result<Patch> Apply(BinaryImage image, long offset, byte[] bytes)
    {
        if (ArchGate.Refusal(image, "patching") is { } refusal) return Result<Patch>.Fail(refusal);
        if (bytes.Length > 0 && image.Patches.FirstOrDefault(patch => Overlaps(patch, offset, bytes.Length) && (patch.Offset != offset || patch.Replacement.Length != bytes.Length)) is { } other)
            return Result<Patch>.Fail($"patch at file offset 0x{offset:X} overlaps the patch at 0x{other.Offset:X}; revert all patches first");
        return ApplyRaw(image, offset, bytes, record: true);
    }

    private static bool Overlaps(Patch patch, long offset, int length) =>
        patch.Offset < offset + length && offset < patch.Offset + patch.Replacement.Length;

    internal static Result<Patch> ApplyRaw(BinaryImage image, long offset, byte[] bytes, bool record)
    {
        if (bytes.Length == 0) return Result<Patch>.Fail("nothing to write");
        if (offset < 0 || offset + bytes.Length > image.Raw.Length)
            return Result<Patch>.Fail($"patch at file offset 0x{offset:X} (+{bytes.Length}) is outside the file");

        var original = image.Raw.AsSpan((int)offset, bytes.Length).ToArray();

        var existing = image.Patches.FirstOrDefault(p => p.Offset == offset && p.Replacement.Length == bytes.Length);
        if (existing is not null) original = existing.Original;

        bytes.CopyTo(image.Raw, (int)offset);
        var patch = new Patch(offset, original, (byte[])bytes.Clone());
        if (record)
        {
            image.Patches.RemoveAll(p => p.Offset == offset);
            image.Patches.Add(patch);
        }
        Invalidate(image, offset, bytes.Length);
        return Result<Patch>.Ok(patch);
    }

    public static Result<bool> Revert(BinaryImage image, Patch patch)
    {
        var applied = ApplyRaw(image, patch.Offset, patch.Original, record: false);
        if (!applied.IsOk) return Result<bool>.Fail(applied.Error!);
        image.Patches.RemoveAll(p => p.Offset == patch.Offset);
        return Result<bool>.Ok(true);
    }

    public static Result<Patch> PatchAssembly(BinaryImage image, ulong address, string assembly)
    {
        if (ArchGate.Refusal(image, "assembly patches") is { } refusal) return Result<Patch>.Fail(refusal);
        var assembled = Arm64Assembler.Assemble(assembly, address);
        if (!assembled.IsOk) return Result<Patch>.Fail(assembled.Error!);
        if (image.VaddrToOffset(address) is not { } offset) return Result<Patch>.Fail($"address 0x{address:X} is not mapped in the file");
        return Apply(image, (long)offset, assembled.Value!);
    }

    public static Result<bool> Export(BinaryImage image, string path)
    {
        try
        {
            File.WriteAllBytes(path, image.Raw);
            return Result<bool>.Ok(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"failed to write {path}: {exception.Message}");
        }
    }

    private static void Invalidate(BinaryImage image, long offset, int length)
    {
        ulong? start = image.OffsetToVaddr((ulong)offset);
        if (start is null) return;
        ulong end = start.Value + (ulong)length;
        image.ChangedCode.Add((start.Value, end));
        foreach (var function in image.Functions)
        {
            if (function.Addr < end && function.End > start.Value)
            {
                function.Instructions.Clear();
                function.BasicBlocks.Clear();
                function.PseudoC = null;
            }
        }
    }
}
