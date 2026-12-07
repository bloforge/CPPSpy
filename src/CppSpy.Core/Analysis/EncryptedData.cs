namespace CppSpy.Core.Analysis;

public static class EncryptedData
{
    public const string SectionName = ".encrypted";
    private const int Smallest = 1 << 20;
    private const double Threshold = 7.95;

    public static long Size(BinaryImage image) => image.Sections.Where(s => s.Name.StartsWith(SectionName, StringComparison.Ordinal)).Sum(s => (long)s.Size);

    internal static bool Looks(ReadOnlySpan<byte> data) => data.Length >= Smallest && Entropy(data) >= Threshold;

    private static double Entropy(ReadOnlySpan<byte> data)
    {
        var counts = new long[256];
        foreach (byte value in data) counts[value]++;
        double entropy = 0;
        foreach (long count in counts)
            if (count > 0) entropy -= (double)count / data.Length * Math.Log2((double)count / data.Length);
        return entropy;
    }
}
