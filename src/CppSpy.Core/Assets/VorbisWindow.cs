namespace CppSpy.Core.Assets;

internal static class VorbisWindow
{
    public static float[] Build(int blockSize, int leftSlope, int rightSlope)
    {
        var window = new float[blockSize];
        int half = blockSize / 2;
        int leftStart = blockSize / 4 - leftSlope / 2;
        for (int i = 0; i < half; i++)
        {
            if (i < leftStart) window[i] = 0;
            else if (i < leftStart + leftSlope) window[i] = Slope(leftSlope, i - leftStart);
            else window[i] = 1;
        }
        int rightStart = 3 * blockSize / 4 - rightSlope / 2;
        for (int i = half; i < blockSize; i++)
        {
            if (i < rightStart) window[i] = 1;
            else if (i < rightStart + rightSlope) window[i] = Slope(rightSlope, rightSlope - 1 - (i - rightStart));
            else window[i] = 0;
        }
        return window;
    }

    private static float Slope(int length, int index)
    {
        double inner = Math.Sin(Math.PI * (index + 0.5) / (2 * length));
        return (float)Math.Sin(Math.PI / 2 * inner * inner);
    }
}
