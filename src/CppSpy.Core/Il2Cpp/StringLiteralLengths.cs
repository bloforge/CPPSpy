namespace CppSpy.Core.Il2Cpp;

internal static class StringLiteralLengths
{
    public static StringLiteralDef[] WithLengths(int[] dataIndices, long dataSize)
    {
        var result = new StringLiteralDef[dataIndices.Length];
        for (int i = 0; i < dataIndices.Length; i++)
        {
            int start = dataIndices[i];
            bool inside = start >= 0 && start <= dataSize;
            long end = i + 1 < dataIndices.Length && dataIndices[i + 1] >= start && dataIndices[i + 1] <= dataSize ? dataIndices[i + 1] : dataSize;
            result[i] = new StringLiteralDef(inside ? (uint)(end - start) : 0, start);
        }
        return HasEndMarker(dataIndices, dataSize) ? result[..^1] : result;
    }

    public static bool HasEndMarker(int[] dataIndices, long dataSize) => dataIndices.Length > 1 && dataIndices[^1] == dataSize;
}
