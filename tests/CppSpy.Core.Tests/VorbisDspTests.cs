using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class VorbisDspTests
{
    [Theory]
    [InlineData(64)]
    [InlineData(256)]
    [InlineData(2048)]
    public void InverseMdctMatchesDirectDefinition(int blockSize)
    {
        int n = blockSize / 2;
        var coefficients = new float[n];
        for (int k = 0; k < n; k++) coefficients[k] = (float)Math.Sin(0.37 * k + 0.2) * 0.5f;
        var output = new float[blockSize];
        new VorbisMdct(blockSize).Inverse(coefficients, output);
        for (int i = 0; i < blockSize; i++)
        {
            double expected = 0;
            for (int k = 0; k < n; k++)
            {
                expected += coefficients[k] * Math.Cos(Math.PI / n * (i + 0.5 + n / 2.0) * (k + 0.5));
            }
            Assert.Equal(expected, output[i], 3);
        }
    }

    [Theory]
    [InlineData(64, 32, 32)]
    [InlineData(2048, 256, 1024)]
    [InlineData(2048, 1024, 1024)]
    public void WindowsArePowerComplementaryAcrossTheOverlap(int blockSize, int leftSlope, int rightSlope)
    {
        float[] window = VorbisWindow.Build(blockSize, leftSlope, rightSlope);
        int center = blockSize / 4;
        int slope = leftSlope;
        for (int i = 0; i < slope; i++)
        {
            int a = center - slope / 2 + i;
            int b = center - slope / 2 + (slope - 1 - i);
            Assert.Equal(1.0, window[a] * window[a] + window[b] * window[b], 5);
        }
        int rightCenter = 3 * blockSize / 4;
        for (int i = 0; i < rightSlope; i++)
        {
            int a = rightCenter - rightSlope / 2 + i;
            int b = rightCenter - rightSlope / 2 + (rightSlope - 1 - i);
            Assert.Equal(1.0, window[a] * window[a] + window[b] * window[b], 5);
        }
    }
}
