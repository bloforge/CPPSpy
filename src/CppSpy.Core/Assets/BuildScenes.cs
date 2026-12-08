namespace CppSpy.Core.Assets;

public sealed record BuildScene(int Index, string Path, string Name, string LevelFile);

public static class BuildScenes
{
    private const int BuildSettingsClassId = 141;
    private const int MaxScenes = 4096;

    public static Result<IReadOnlyList<BuildScene>> Read(SerializedFile file)
    {
        var obj = file.Objects.FirstOrDefault(candidate => candidate.ClassId == BuildSettingsClassId);
        if (obj is null) return Result<IReadOnlyList<BuildScene>>.Fail("no build settings in this file");
        var bytes = file.ObjectBytes(obj);
        return bytes.IsOk ? Parse(bytes.Value!, file.BigEndian) : Result<IReadOnlyList<BuildScene>>.Fail(bytes.Error!);
    }

    internal static Result<IReadOnlyList<BuildScene>> Parse(byte[] data, bool bigEndian)
    {
        try
        {
            var cursor = new ByteCursor(data, 0, data.Length, bigEndian);
            int count = cursor.ReadInt32();
            if (count < 0 || count > MaxScenes) return Result<IReadOnlyList<BuildScene>>.Fail("scene count is out of range");
            var scenes = new List<BuildScene>(count);
            for (int i = 0; i < count; i++)
            {
                string path = cursor.ReadLengthPrefixedString();
                scenes.Add(new BuildScene(i, path, NameOf(path), $"level{i}"));
            }
            return Result<IReadOnlyList<BuildScene>>.Ok(scenes);
        }
        catch (AssetFormatException exception)
        {
            return Result<IReadOnlyList<BuildScene>>.Fail(exception.Message);
        }
    }

    private static string NameOf(string path)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
        return name.Length == 0 ? path : name;
    }
}
