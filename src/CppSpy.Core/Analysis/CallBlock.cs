using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class CallBlock
{
    public static (List<ulong> Calls, int TailCalls) Find(BinaryImage image, ulong target)
    {
        var calls = new List<ulong>();
        int tailCalls = 0;
        foreach (var reference in image.XRefs.To(target))
        {
            if (reference.Kind == XRefKind.Data || image.ReadAt(reference.Src, 4) is not { Length: 4 } memory) continue;
            uint word = BitConverter.ToUInt32(memory.Span);
            if (IsCallTo(word, reference.Src, target)) calls.Add(reference.Src);
            else if (A64.IsB(word) && A64.BranchTarget(reference.Src, word) == target) tailCalls++;
        }
        calls.Sort();
        return (calls.Distinct().ToList(), tailCalls);
    }

    internal static bool IsCallTo(uint word, ulong address, ulong target) =>
        A64.IsBl(word) && A64.BranchTarget(address, word) == target;
}
