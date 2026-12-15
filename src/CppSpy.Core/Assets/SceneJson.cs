using System.Globalization;
using System.Numerics;
using System.Text.Json;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class SceneJson
{
    private const int TransformClassId = 4;
    private const int MonoBehaviourClassId = 114;
    private const int RectTransformClassId = 224;
    private const int MaxEmbeddedDepth = 1000;

    public static Result<int> Write(SerializedFile file, string fileName, Il2CppProgram? program, Stream output, CancellationToken token = default)
    {
        var roots = SceneHierarchy.Build(file, token);
        if (roots.Count == 0) return Result<int>.Fail($"{fileName} has no transforms");
        int count = 0;
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("file", fileName);
        writer.WriteString("unityVersion", file.UnityVersion);
        writer.WriteStartArray("roots");
        foreach (var root in roots) count += WriteNode(writer, file, fileName, program, root, token);
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.Flush();
        return Result<int>.Ok(count);
    }

    private static int WriteNode(Utf8JsonWriter writer, SerializedFile file, string fileName, Il2CppProgram? program, HierarchyNode node, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        writer.WriteStartObject();
        writer.WriteString("name", node.Name);
        var transform = ReadTransform(file, node.PathId);
        var gameObject = transform is null ? null : ReadGameObject(file, transform.GameObject);
        if (transform is not null) WritePointer(writer, "gameObject", transform.GameObject);
        if (gameObject is not null)
        {
            writer.WriteBoolean("active", gameObject.IsActive);
            writer.WriteNumber("layer", gameObject.Layer);
            writer.WriteNumber("tag", gameObject.Tag);
        }
        if (transform is not null) WriteTransform(writer, node.PathId, transform);
        writer.WriteStartArray("components");
        foreach (var pointer in gameObject?.Components ?? []) WriteComponent(writer, file, fileName, program, pointer, token);
        writer.WriteEndArray();
        int count = 1;
        writer.WriteStartArray("children");
        foreach (var child in node.Children) count += WriteNode(writer, file, fileName, program, child, token);
        writer.WriteEndArray();
        writer.WriteEndObject();
        return count;
    }

    private static TransformInfo? ReadTransform(SerializedFile file, long pathId)
    {
        if (!file.ObjectsByPathId.TryGetValue(pathId, out var obj)) return null;
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return null;
        var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
        return info.IsOk ? info.Value : null;
    }

    private static GameObjectInfo? ReadGameObject(SerializedFile file, ObjectPointer pointer)
    {
        if (!pointer.IsLocal || !file.ObjectsByPathId.TryGetValue(pointer.PathId, out var obj)) return null;
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return null;
        var info = GameObjectInfo.Read(bytes.Value!, file.BigEndian);
        return info.IsOk ? info.Value : null;
    }

    private static void WriteTransform(Utf8JsonWriter writer, long pathId, TransformInfo transform)
    {
        writer.WriteStartObject("transform");
        writer.WriteNumber("fileId", 0);
        writer.WriteNumber("pathId", pathId);
        WriteVector(writer, "position", transform.LocalPosition);
        writer.WriteStartObject("rotation");
        WriteFloat(writer, "x", transform.LocalRotation.X);
        WriteFloat(writer, "y", transform.LocalRotation.Y);
        WriteFloat(writer, "z", transform.LocalRotation.Z);
        WriteFloat(writer, "w", transform.LocalRotation.W);
        writer.WriteEndObject();
        WriteVector(writer, "scale", transform.LocalScale);
        writer.WriteEndObject();
    }

    private static void WriteVector(Utf8JsonWriter writer, string name, Vector3 value)
    {
        writer.WriteStartObject(name);
        WriteFloat(writer, "x", value.X);
        WriteFloat(writer, "y", value.Y);
        WriteFloat(writer, "z", value.Z);
        writer.WriteEndObject();
    }

    private static void WriteFloat(Utf8JsonWriter writer, string name, float value)
    {
        if (float.IsFinite(value)) writer.WriteNumber(name, value);
        else writer.WriteString(name, value.ToString(CultureInfo.InvariantCulture));
    }

    private static void WritePointer(Utf8JsonWriter writer, string name, ObjectPointer pointer)
    {
        writer.WriteStartObject(name);
        writer.WriteNumber("fileId", pointer.FileId);
        writer.WriteNumber("pathId", pointer.PathId);
        writer.WriteEndObject();
    }

    private static void WriteComponent(Utf8JsonWriter writer, SerializedFile file, string fileName, Il2CppProgram? program, ObjectPointer pointer, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        writer.WriteStartObject();
        writer.WriteNumber("fileId", pointer.FileId);
        writer.WriteNumber("pathId", pointer.PathId);
        if (!pointer.IsLocal || !file.ObjectsByPathId.TryGetValue(pointer.PathId, out var obj))
        {
            writer.WriteString("type", "missing component");
            writer.WriteEndObject();
            return;
        }
        writer.WriteString("type", SerializedFile.ClassName(obj.ClassId));
        if (obj.ClassId is not (TransformClassId or RectTransformClassId)) WriteValues(writer, file, fileName, program, obj);
        writer.WriteEndObject();
    }

    private static void WriteValues(Utf8JsonWriter writer, SerializedFile file, string fileName, Il2CppProgram? program, SerializedObject obj)
    {
        Result<string> values;
        if (obj.ClassId == MonoBehaviourClassId)
        {
            var script = file.MonoScript(obj);
            if (script is not null)
            {
                writer.WriteStartObject("script");
                writer.WriteString("class", script.ClassName);
                writer.WriteString("namespace", script.Namespace);
                writer.WriteString("assembly", script.AssemblyName);
                writer.WriteEndObject();
            }
            values = AssetPreview.ScriptValues(new AssetRow(fileName, file, obj, "MonoBehaviour", file.ObjectName(obj), script), program);
        }
        else
        {
            values = TreeObjectReader.Json(file, obj);
        }
        if (!values.IsOk)
        {
            writer.WriteString("error", values.Error);
            return;
        }
        using var document = JsonDocument.Parse(values.Value!, new JsonDocumentOptions { MaxDepth = MaxEmbeddedDepth });
        writer.WritePropertyName("values");
        document.RootElement.WriteTo(writer);
    }
}
