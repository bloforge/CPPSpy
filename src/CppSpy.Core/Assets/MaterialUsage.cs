namespace CppSpy.Core.Assets;

public static class MaterialUsage
{
    public static IReadOnlyList<AssetRow> Find(AssetCatalog catalog, AssetRow texture)
    {
        string textureFile = Path.GetFileName(texture.File);
        long pathId = texture.Object.PathId;
        var materials = new List<AssetRow>();
        foreach (var row in catalog.Rows)
        {
            if (row.TypeName != "Material") continue;
            var read = MaterialReader.Read(row.Serialized, row.Object);
            if (!read.IsOk) continue;
            if (read.Value!.Textures.Any(slot => Points(row, slot.Texture, textureFile, pathId))) materials.Add(row);
        }
        return materials;
    }

    private static bool Points(AssetRow row, ObjectPointer pointer, string textureFile, long pathId)
    {
        if (pointer.PathId != pathId) return false;
        string file = pointer.FileId == 0 ? Path.GetFileName(row.File) : ExternalFileName(row.Serialized, pointer.FileId);
        return string.Equals(file, textureFile, StringComparison.OrdinalIgnoreCase);
    }

    private static string ExternalFileName(SerializedFile file, int fileId)
    {
        var externals = file.Externals;
        return fileId > 0 && fileId <= externals.Count ? Path.GetFileName(externals[fileId - 1]) : string.Empty;
    }
}
