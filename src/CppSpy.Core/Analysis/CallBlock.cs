using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class CallBlock
{
    public const uint Ret = 0xD65F03C0;

    public static (List<ulong> Calls, List<ulong> TailCalls) Find(BinaryImage image, ulong target)
    {
        var calls = new List<ulong>();
        var tailCalls = new List<ulong>();
        foreach (var reference in image.XRefs.To(target))
        {
            if (reference.Kind == XRefKind.Data || image.ReadAt(reference.Src, 4) is not { Length: 4 } memory) continue;
            uint word = BitConverter.ToUInt32(memory.Span);
            if (IsCallTo(word, reference.Src, target)) calls.Add(reference.Src);
            else if (IsTailCallTo(word, reference.Src, target)) tailCalls.Add(reference.Src);
        }
        calls.Sort();
        tailCalls.Sort();
        return (calls.Distinct().ToList(), tailCalls.Distinct().ToList());
    }

    internal static bool IsCallTo(uint word, ulong address, ulong target) =>
        A64.IsBl(word) && A64.BranchTarget(address, word) == target;

    internal static bool IsTailCallTo(uint word, ulong address, ulong target) =>
        A64.IsB(word) && A64.BranchTarget(address, word) == target;
}
