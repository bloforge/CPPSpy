using System.Numerics;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public sealed record InspectedObjectRef(long PathId, string Label, string Name);

public sealed record InspectedTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale, int ChildCount, long ParentPathId);

public sealed record InspectedGameObject(long PathId, GameObjectInfo Info, IReadOnlyList<InspectedObjectRef> Components,
    InspectedTransform? Transform, IReadOnlyList<InspectedObjectRef> ReferencedBy, IReadOnlyList<ComponentSection> Sections);

public static class SceneInspector
{
    private const int GameObjectClassId = 1;
    private const int TransformClassId = 4;
    private const int MonoBehaviourClassId = 114;
    private const int RectTransformClassId = 224;
    private const int ReferrerLimit = 500;

    public static Result<InspectedGameObject> Describe(SerializedFile file, string fileName, long pathId, Il2CppProgram? program, Func<ObjectPointer, AssetRow?> resolve, CancellationToken token = default)
    {
        if (!file.ObjectsByPathId.TryGetValue(pathId, out var start)) return Result<InspectedGameObject>.Fail("object is not in this file");
        if (ResolveGameObject(file, start) is not { } obj) return Result<InspectedGameObject>.Fail("object is not a GameObject or Transform");
        pathId = obj.PathId;
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<InspectedGameObject>.Fail(bytes.Error!);
        var info = GameObjectInfo.Read(bytes.Value!, file.BigEndian);
        if (!info.IsOk) return Result<InspectedGameObject>.Fail(info.Error!);

        var components = new List<InspectedObjectRef>();
        var sections = new List<ComponentSection>();
        InspectedTransform? transform = null;
        foreach (var pointer in info.Value!.Components)
        {
            token.ThrowIfCancellationRequested();
            if (!pointer.IsLocal || !file.ObjectsByPathId.TryGetValue(pointer.PathId, out var component))
            {
                components.Add(new InspectedObjectRef(pointer.PathId, "missing component", string.Empty));
                continue;
            }
            components.Add(Ref(file, component));
            sections.Add(ComponentValues.Describe(file, fileName, component, program, resolve));
            transform ??= ReadTransform(file, component);
        }

        var referrers = ObjectReferences.Referrers(file, pathId, token).Take(ReferrerLimit).Select(referrer => Ref(file, referrer)).ToList();
        return Result<InspectedGameObject>.Ok(new InspectedGameObject(pathId, info.Value!, components, transform, referrers, sections));
    }

    private static SerializedObject? ResolveGameObject(SerializedFile file, SerializedObject obj)
    {
        if (obj.ClassId == GameObjectClassId) return obj;
        if (obj.ClassId is not (TransformClassId or RectTransformClassId)) return null;
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return null;
        var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
        if (!info.IsOk || !info.Value!.GameObject.IsLocal) return null;
        return file.ObjectsByPathId.TryGetValue(info.Value.GameObject.PathId, out var target) && target.ClassId == GameObjectClassId ? target : null;
    }

    private static InspectedObjectRef Ref(SerializedFile file, SerializedObject obj)
    {
        string label = obj.ClassId == MonoBehaviourClassId ? file.MonoScript(obj)?.ClassName ?? "MonoBehaviour" : SerializedFile.ClassName(obj.ClassId);
        return new InspectedObjectRef(obj.PathId, label, file.ObjectName(obj));
    }

    private static InspectedTransform? ReadTransform(SerializedFile file, SerializedObject obj)
    {
        if (obj.ClassId is not (TransformClassId or RectTransformClassId)) return null;
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return null;
        var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
        if (!info.IsOk) return null;
        var value = info.Value!;
        long parent = value.Father.IsLocal ? value.Father.PathId : 0;
        return new InspectedTransform(value.LocalPosition, value.LocalRotation, value.LocalScale, value.Children.Count, parent);
    }
}
