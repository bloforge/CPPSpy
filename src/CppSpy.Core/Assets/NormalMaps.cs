namespace CppSpy.Core.Assets;

public enum NormalLayout
{
    None,
    RedGreen,
    AlphaGreen,
}

public static class NormalMaps
{
    private const int MaxSamples = 4096;
    private const double Tolerance = 1.02;
    private const double MinFit = 0.98;

    public static NormalLayout Detect(byte[] rgba)
    {
        int pixels = rgba.Length / 4;
        if (pixels == 0) return NormalLayout.None;
        int step = Math.Max(1, pixels / MaxSamples);
        if (Fits(rgba, step, 0)) return NormalLayout.RedGreen;
        if (Fits(rgba, step, 3)) return NormalLayout.AlphaGreen;
        return NormalLayout.None;
    }

    public static byte[] Rebuild(byte[] rgba, NormalLayout layout)
    {
        var result = new byte[rgba.Length];
        int xChannel = layout == NormalLayout.AlphaGreen ? 3 : 0;
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            double x = Unpack(rgba[i + xChannel]);
            double y = Unpack(rgba[i + 1]);
            double z = Math.Sqrt(Math.Max(0, 1 - x * x - y * y));
            result[i] = Pack(x);
            result[i + 1] = rgba[i + 1];
            result[i + 2] = Pack(z);
            result[i + 3] = 255;
        }
        return result;
    }

    public static byte[] Opaque(byte[] rgba)
    {
        var result = (byte[])rgba.Clone();
        for (int i = 3; i < result.Length; i += 4) result[i] = 255;
        return result;
    }

    private static bool Fits(byte[] rgba, int step, int xChannel)
    {
        int total = 0, inside = 0;
        for (int pixel = 0; pixel < rgba.Length / 4; pixel += step)
        {
            int i = pixel * 4;
            double x = Unpack(rgba[i + xChannel]);
            double y = Unpack(rgba[i + 1]);
            total++;
            if (x * x + y * y <= Tolerance) inside++;
        }
        return total > 0 && inside >= total * MinFit;
    }

    private static double Unpack(byte value) => value / 255.0 * 2 - 1;

    private static byte Pack(double value) => (byte)Math.Round(Math.Clamp((value + 1) / 2 * 255, 0, 255), MidpointRounding.AwayFromZero);
}
