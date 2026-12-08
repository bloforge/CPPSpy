using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public sealed record ComponentSection(string Title, IReadOnlyList<string> Lines, IReadOnlyList<ObjectPointer> References);

public static class ComponentValues
{
    private const int MonoBehaviourClassId = 114;
    private const int MeshFilterClassId = 33;
    private const int PointerSize = 12;

    public static ComponentSection Describe(SerializedFile file, string fileName, SerializedObject obj, Il2CppProgram? program)
    {
        if (obj.ClassId == MonoBehaviourClassId) return DescribeScript(file, fileName, obj, program);
        if (obj.ClassId == MeshFilterClassId) return DescribeMeshFilter(file, obj);
        return new ComponentSection(SerializedFile.ClassName(obj.ClassId), ["no value reader for this class"], []);
    }

    private static ComponentSection DescribeScript(SerializedFile file, string fileName, SerializedObject obj, Il2CppProgram? program)
    {
        var script = file.MonoScript(obj);
        string title = script?.ClassName ?? "MonoBehaviour";
        var row = new AssetRow(fileName, file, obj, "MonoBehaviour", file.ObjectName(obj), script);
        var values = AssetPreview.ScriptValues(row, program);
        return new ComponentSection(title, [values.IsOk ? values.Value! : values.Error!], []);
    }

    private static ComponentSection DescribeMeshFilter(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return new ComponentSection("MeshFilter", [bytes.Error!], []);
        try
        {
            var cursor = new ByteCursor(bytes.Value!, 0, bytes.Value!.Length, file.BigEndian);
            cursor.Skip(PointerSize);
            var mesh = new ObjectPointer(cursor.ReadInt32(), cursor.ReadInt64());
            if (cursor.Remaining != 0) return new ComponentSection("MeshFilter", ["unexpected data after the mesh pointer"], []);
            string target = mesh.FileId == 0 ? "this file" : $"external file {mesh.FileId}";
            return new ComponentSection("MeshFilter", [$"mesh: {target}, path id {mesh.PathId}"], mesh.PathId == 0 ? [] : [mesh]);
        }
        catch (AssetFormatException exception)
        {
            return new ComponentSection("MeshFilter", [exception.Message], []);
        }
    }
}
