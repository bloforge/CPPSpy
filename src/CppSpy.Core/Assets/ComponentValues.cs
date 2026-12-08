using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public sealed record ComponentSection(string Title, IReadOnlyList<string> Lines, IReadOnlyList<AssetRow> References);

public static class ComponentValues
{
    private const int MonoBehaviourClassId = 114;
    private const int MeshFilterClassId = 33;
    private const int PointerSize = 12;

    public static ComponentSection Describe(SerializedFile file, string fileName, SerializedObject obj, Il2CppProgram? program, Func<ObjectPointer, AssetRow?> resolve)
    {
        if (obj.ClassId == MonoBehaviourClassId) return DescribeScript(file, fileName, obj, program);
        if (obj.ClassId == MeshFilterClassId) return DescribeMeshFilter(file, obj, resolve);
        if (NativeLayouts.Covers(obj.ClassId)) return DescribeNative(file, obj);
        return new ComponentSection(SerializedFile.ClassName(obj.ClassId), ["no value reader for this class"], []);
    }

    private static ComponentSection DescribeNative(SerializedFile file, SerializedObject obj)
    {
        var json = TreeObjectReader.Json(file, obj);
        return new ComponentSection(SerializedFile.ClassName(obj.ClassId), [json.IsOk ? json.Value! : json.Error!], []);
    }

    private static ComponentSection DescribeScript(SerializedFile file, string fileName, SerializedObject obj, Il2CppProgram? program)
    {
        var script = file.MonoScript(obj);
        string title = script?.ClassName ?? "MonoBehaviour";
        var row = new AssetRow(fileName, file, obj, "MonoBehaviour", file.ObjectName(obj), script);
        var values = AssetPreview.ScriptValues(row, program);
        return new ComponentSection(title, [values.IsOk ? values.Value! : values.Error!], []);
    }

    private static ComponentSection DescribeMeshFilter(SerializedFile file, SerializedObject obj, Func<ObjectPointer, AssetRow?> resolve)
    {
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return new ComponentSection("MeshFilter", [bytes.Error!], []);
        try
        {
            var cursor = new ByteCursor(bytes.Value!, 0, bytes.Value!.Length, file.BigEndian);
            cursor.Skip(PointerSize);
            var mesh = new ObjectPointer(cursor.ReadInt32(), cursor.ReadInt64());
            if (cursor.Remaining != 0) return new ComponentSection("MeshFilter", ["unexpected data after the mesh pointer"], []);
            if (mesh.PathId == 0) return new ComponentSection("MeshFilter", ["mesh: none"], []);
            if (resolve(mesh) is not { } target)
            {
                string where = mesh.FileId == 0 ? "not in this file" : $"in external file {mesh.FileId}, which is not loaded";
                return new ComponentSection("MeshFilter", [$"mesh: path id {mesh.PathId} {where}"], []);
            }
            return new ComponentSection("MeshFilter", [$"mesh: {target.TypeName} {target.Name} in {target.File} [{target.Object.PathId}]"], [target]);
        }
        catch (AssetFormatException exception)
        {
            return new ComponentSection("MeshFilter", [exception.Message], []);
        }
    }
}
