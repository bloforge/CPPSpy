namespace CppSpy.Core.Il2Cpp;

internal static class StringLiteralLengths
{
    public static StringLiteralDef[] WithLengths(int[] dataIndices, long dataSize)
    {
        var starts = dataIndices.Where(i => i >= 0 && i < dataSize).Distinct().Order().ToArray();
        var result = new StringLiteralDef[dataIndices.Length];
        for (int i = 0; i < dataIndices.Length; i++)
        {
            int start = dataIndices[i];
            if (start < 0 || start >= dataSize)
            {
                result[i] = new StringLiteralDef(0, start);
                continue;
            }
            int next = Array.BinarySearch(starts, start);
            long end = next + 1 < starts.Length ? starts[next + 1] : dataSize;
            result[i] = new StringLiteralDef((uint)(end - start), start);
        }
        return result;
    }
}
