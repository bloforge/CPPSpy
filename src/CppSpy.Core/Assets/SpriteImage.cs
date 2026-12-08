namespace CppSpy.Core.Assets;

public static class SpriteImage
{
    private const int Texture2DClassId = 28;
    private const int BytesPerPixel = 4;

    public static Result<SpriteInfo> ReadSprite(AssetRow row)
    {
        if (row.TypeName != "Sprite") return Result<SpriteInfo>.Fail("only Sprite objects can be read as sprites");
        var bytes = row.Serialized.ObjectBytes(row.Object);
        if (!bytes.IsOk) return Result<SpriteInfo>.Fail(bytes.Error!);
        return SpriteReader.Read(bytes.Value!, row.Serialized.UnityVersion, row.Serialized.BigEndian);
    }

    public static Result<DecodedTexture> Decode(AssetCatalog catalog, AssetRow row)
    {
        var sprite = ReadSprite(row);
        if (!sprite.IsOk) return Result<DecodedTexture>.Fail(sprite.Error!);
        var texture = FindTexture(catalog, row, sprite.Value!.Texture);
        if (!texture.IsOk) return Result<DecodedTexture>.Fail(texture.Error!);
        var decoded = TextureImage.Decode(texture.Value!, catalog.Streams, TextureReader.MaxSide);
        if (!decoded.IsOk) return Result<DecodedTexture>.Fail(decoded.Error!);
        return Cut(sprite.Value!, decoded.Value!);
    }

    public static Result<byte[]> Png(AssetCatalog catalog, AssetRow row)
    {
        var image = Decode(catalog, row);
        if (!image.IsOk) return Result<byte[]>.Fail(image.Error!);
        return PngWriter.Encode(image.Value!.Width, image.Value!.Height, image.Value!.Rgba);
    }

    public static Result<AssetRow> FindTexture(AssetCatalog catalog, AssetRow sprite, ObjectPointer pointer)
    {
        if (pointer.PathId == 0) return Result<AssetRow>.Fail("sprite has no texture");
        if (pointer.FileId == 0)
        {
            if (!sprite.Serialized.ObjectsByPathId.TryGetValue(pointer.PathId, out var local) || local.ClassId != Texture2DClassId)
                return Result<AssetRow>.Fail($"sprite texture {pointer.PathId} is not in its file");
            return Result<AssetRow>.Ok(new AssetRow(sprite.File, sprite.Serialized, local, "Texture2D", sprite.Serialized.ObjectName(local)));
        }
        if (pointer.FileId < 0 || pointer.FileId > sprite.Serialized.Externals.Count)
            return Result<AssetRow>.Fail("sprite texture points to an unknown file");
        string key = Path.GetFileName(sprite.Serialized.Externals[pointer.FileId - 1]);
        var found = catalog.Rows.FirstOrDefault(row => row.Object.ClassId == Texture2DClassId && row.Object.PathId == pointer.PathId && string.Equals(Path.GetFileName(row.File), key, StringComparison.OrdinalIgnoreCase));
        return found is null
            ? Result<AssetRow>.Fail($"sprite texture is in {key}, which is not loaded")
            : Result<AssetRow>.Ok(found);
    }

    public static IReadOnlyList<AssetRow> SpritesOn(AssetCatalog catalog, AssetRow texture)
    {
        var sprites = new List<AssetRow>();
        foreach (var row in catalog.Rows)
        {
            if (row.TypeName != "Sprite") continue;
            var sprite = ReadSprite(row);
            if (!sprite.IsOk || sprite.Value!.Texture.PathId != texture.Object.PathId) continue;
            if (UsesTexture(row, sprite.Value!.Texture, texture)) sprites.Add(row);
        }
        return sprites;
    }

    private static bool UsesTexture(AssetRow sprite, ObjectPointer pointer, AssetRow texture)
    {
        if (pointer.FileId == 0) return ReferenceEquals(sprite.Serialized, texture.Serialized);
        if (pointer.FileId < 0 || pointer.FileId > sprite.Serialized.Externals.Count) return false;
        string key = Path.GetFileName(sprite.Serialized.Externals[pointer.FileId - 1]);
        return string.Equals(key, Path.GetFileName(texture.File), StringComparison.OrdinalIgnoreCase);
    }

    public static Result<DecodedTexture> Cut(SpriteInfo sprite, DecodedTexture texture)
    {
        var rect = sprite.Rect;
        if (!IsFinite(rect.X, rect.Y, rect.Width, rect.Height)) return Result<DecodedTexture>.Fail("sprite rect is not a number");
        int width = (int)MathF.Round(rect.Width);
        int height = (int)MathF.Round(rect.Height);
        int left = (int)MathF.Round(rect.X);
        int bottom = (int)MathF.Round(rect.Y);
        if (width is < 1 or > TextureReader.MaxSide || height is < 1 or > TextureReader.MaxSide)
            return Result<DecodedTexture>.Fail($"sprite size {width}x{height} is not valid");
        if (left < 0 || bottom < 0 || left + width > texture.Width || bottom + height > texture.Height)
            return Result<DecodedTexture>.Fail("sprite lies outside its texture");

        var content = sprite.TextureRect;
        if (!IsFinite(content.X, content.Y, content.Width, content.Height)) return Result<DecodedTexture>.Fail("sprite texture rect is not a number");
        int contentLeft = (int)MathF.Round(content.X);
        int contentBottom = (int)MathF.Round(content.Y);
        int contentWidth = (int)MathF.Round(content.Width);
        int contentHeight = (int)MathF.Round(content.Height);
        if (contentWidth < 1 || contentHeight < 1)
            return Result<DecodedTexture>.Fail("sprite texture rect is not valid");
        int rotation = sprite.PackingRotation;
        bool turned = rotation == SpriteInfo.Rotate90;
        int storedWidth = turned ? contentHeight : contentWidth;
        int storedHeight = turned ? contentWidth : contentHeight;
        if (contentLeft < 0 || contentBottom < 0 || contentLeft + storedWidth > texture.Width || contentBottom + storedHeight > texture.Height)
            return Result<DecodedTexture>.Fail("sprite pixels lie outside their texture");

        var stored = Region(texture, contentLeft, contentBottom, storedWidth, storedHeight);
        var pixels = Oriented(stored, storedWidth, storedHeight, rotation);
        var output = new byte[width * height * BytesPerPixel];
        Place(output, width, height, pixels, contentWidth, contentHeight, contentLeft - left, contentBottom - bottom);
        return Result<DecodedTexture>.Ok(new DecodedTexture(width, height, output));
    }

    private static bool IsFinite(params float[] values) => values.All(float.IsFinite);

    private static byte[] Region(DecodedTexture texture, int left, int bottom, int width, int height)
    {
        var region = new byte[width * height * BytesPerPixel];
        int stride = texture.Width * BytesPerPixel;
        int rowBytes = width * BytesPerPixel;
        for (int y = 0; y < height; y++)
        {
            int sourceRow = texture.Height - bottom - height + y;
            Array.Copy(texture.Rgba, sourceRow * stride + left * BytesPerPixel, region, y * rowBytes, rowBytes);
        }
        return region;
    }

    internal static byte[] Oriented(byte[] pixels, int width, int height, int rotation)
    {
        return rotation switch
        {
            SpriteInfo.FlipHorizontal => FlipColumns(pixels, width, height),
            SpriteInfo.FlipVertical => FlipRows(pixels, width, height),
            SpriteInfo.Rotate180 => FlipRows(FlipColumns(pixels, width, height), width, height),
            SpriteInfo.Rotate90 => RotateCounterClockwise(pixels, width, height),
            _ => pixels,
        };
    }

    private static byte[] FlipColumns(byte[] pixels, int width, int height)
    {
        var result = new byte[pixels.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                Array.Copy(pixels, (y * width + x) * BytesPerPixel, result, (y * width + (width - 1 - x)) * BytesPerPixel, BytesPerPixel);
        }
        return result;
    }

    private static byte[] FlipRows(byte[] pixels, int width, int height)
    {
        var result = new byte[pixels.Length];
        int rowBytes = width * BytesPerPixel;
        for (int y = 0; y < height; y++)
            Array.Copy(pixels, y * rowBytes, result, (height - 1 - y) * rowBytes, rowBytes);
        return result;
    }

    private static byte[] RotateCounterClockwise(byte[] pixels, int width, int height)
    {
        var result = new byte[pixels.Length];
        for (int y = 0; y < width; y++)
        {
            for (int x = 0; x < height; x++)
                Array.Copy(pixels, (x * width + (width - 1 - y)) * BytesPerPixel, result, (y * height + x) * BytesPerPixel, BytesPerPixel);
        }
        return result;
    }

    private static void Place(byte[] output, int width, int height, byte[] content, int contentWidth, int contentHeight, int offsetX, int offsetBottom)
    {
        for (int y = 0; y < contentHeight; y++)
        {
            int destinationRow = height - offsetBottom - contentHeight + y;
            if (destinationRow < 0 || destinationRow >= height) continue;
            for (int x = 0; x < contentWidth; x++)
            {
                int destinationColumn = offsetX + x;
                if (destinationColumn < 0 || destinationColumn >= width) continue;
                Array.Copy(content, (y * contentWidth + x) * BytesPerPixel, output, (destinationRow * width + destinationColumn) * BytesPerPixel, BytesPerPixel);
            }
        }
    }
}
