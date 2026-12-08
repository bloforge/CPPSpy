namespace CppSpy.Core.Assets;

public sealed class GltfImages(IReadOnlyDictionary<string, StreamSource> streams, int maxSide)
{
    private const int Texture2DClassId = 28;

    private readonly Dictionary<(SerializedFile, long), int?> _indices = [];

    public List<GltfScene.Image> Items { get; } = [];

    public int? Add(SerializedFile file, SerializedObject texture)
    {
        if (texture.ClassId != Texture2DClassId) return null;
        if (_indices.TryGetValue((file, texture.PathId), out int? known)) return known;
        int? result = null;
        var row = new AssetRow(string.Empty, file, texture, "Texture2D", file.ObjectName(texture));
        var decoded = TextureImage.Decode(row, streams, TextureReader.MaxSide);
        if (decoded.IsOk)
        {
            var fitted = Fit(decoded.Value!, maxSide);
            var png = PngWriter.Encode(fitted.Width, fitted.Height, fitted.Rgba);
            if (png.IsOk)
            {
                Items.Add(new GltfScene.Image(row.Name.Length == 0 ? $"texture {texture.PathId}" : row.Name, png.Value!));
                result = Items.Count - 1;
            }
        }
        _indices[(file, texture.PathId)] = result;
        return result;
    }

    internal static DecodedTexture Fit(DecodedTexture source, int limit)
    {
        int largest = Math.Max(source.Width, source.Height);
        if (largest <= limit) return source;
        int factor = (largest + limit - 1) / limit;
        int width = Math.Max(1, source.Width / factor);
        int height = Math.Max(1, source.Height / factor);
        var rgba = new byte[(long)width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int sumR = 0, sumG = 0, sumB = 0, sumA = 0, count = 0;
                for (int sy = y * factor; sy < Math.Min(source.Height, (y + 1) * factor); sy++)
                {
                    for (int sx = x * factor; sx < Math.Min(source.Width, (x + 1) * factor); sx++)
                    {
                        int index = (sy * source.Width + sx) * 4;
                        sumR += source.Rgba[index];
                        sumG += source.Rgba[index + 1];
                        sumB += source.Rgba[index + 2];
                        sumA += source.Rgba[index + 3];
                        count++;
                    }
                }
                int target = (y * width + x) * 4;
                rgba[target] = (byte)(sumR / count);
                rgba[target + 1] = (byte)(sumG / count);
                rgba[target + 2] = (byte)(sumB / count);
                rgba[target + 3] = (byte)(sumA / count);
            }
        }
        return new DecodedTexture(width, height, rgba);
    }
}
