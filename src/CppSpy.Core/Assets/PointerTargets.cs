namespace CppSpy.Core.Assets;

public static class PointerTargets
{
    public static AssetRow? Find(AssetCatalog? catalog, SerializedFile file, string fileName, ObjectPointer pointer)
    {
        if (pointer.PathId == 0) return null;
        if (pointer.FileId == 0)
        {
            if (!file.ObjectsByPathId.TryGetValue(pointer.PathId, out var local)) return null;
            return new AssetRow(fileName, file, local, SerializedFile.ClassName(local.ClassId), file.ObjectName(local));
        }
        if (catalog is null || pointer.FileId < 0 || pointer.FileId > file.Externals.Count) return null;
        string name = Path.GetFileName(file.Externals[pointer.FileId - 1].Replace('\\', '/'));
        return catalog.Rows.FirstOrDefault(row => string.Equals(row.File, name, StringComparison.OrdinalIgnoreCase) && row.Object.PathId == pointer.PathId);
    }
}
