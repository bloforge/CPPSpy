using System.Numerics;

namespace CppSpy.Core.Assets;

public static class GltfMaterials
{
    private static readonly string[] BaseMapNames = ["_BaseMap", "_MainTex"];
    private static readonly string[] BaseColorNames = ["_BaseColor", "_Color"];
    private static readonly string[] NormalMapNames = ["_BumpMap", "_NormalMap"];
    private static readonly string[] SmoothnessNames = ["_Smoothness", "_Glossiness"];

    public static GltfScene.Material Build(string name, MaterialReader.Info info, Func<ObjectPointer, int?> image)
    {
        var baseColor = Color(info, BaseColorNames) ?? Vector4.One;
        var emissive = Color(info, ["_EmissionColor"]) ?? Vector4.Zero;
        var smoothness = Float(info, SmoothnessNames);
        var (mode, cutoff) = AlphaMode(info);
        return new GltfScene.Material(
            name,
            baseColor,
            Reference(info, BaseMapNames, image),
            Float(info, ["_Metallic"]) ?? 0,
            smoothness is { } value ? Math.Clamp(1 - value, 0, 1) : 1,
            new Vector3(emissive.X, emissive.Y, emissive.Z),
            Reference(info, ["_EmissionMap"], image),
            Reference(info, NormalMapNames, image),
            mode,
            cutoff,
            Float(info, ["_Cull"]) == 0f);
    }

    private static Vector4? Color(MaterialReader.Info info, string[] names)
    {
        foreach (var name in names)
            if (info.Colors.FirstOrDefault(color => color.Name == name) is { Name: not null } found) return found.Color;
        return null;
    }

    private static float? Float(MaterialReader.Info info, string[] names)
    {
        foreach (var name in names)
            if (info.Floats.FirstOrDefault(value => value.Name == name) is { Name: not null } found) return found.Value;
        return null;
    }

    private static GltfScene.TextureRef? Reference(MaterialReader.Info info, string[] names, Func<ObjectPointer, int?> image)
    {
        foreach (var name in names)
        {
            var slot = info.Textures.FirstOrDefault(texture => texture.Name == name && texture.Texture.PathId != 0);
            if (slot is null) continue;
            if (image(slot.Texture) is not { } index) return null;
            float scaleX = slot.Scale.X;
            float scaleY = slot.Scale.Y;
            return new GltfScene.TextureRef(index, new Vector2(scaleX, scaleY), new Vector2(slot.Offset.X, 1 - scaleY - slot.Offset.Y));
        }
        return null;
    }

    private static (string Mode, float Cutoff) AlphaMode(MaterialReader.Info info)
    {
        float cutoff = Float(info, ["_Cutoff"]) ?? 0.5f;
        if (Float(info, ["_Mode"]) is { } mode)
            return mode switch
            {
                1f => ("MASK", cutoff),
                2f or 3f => ("BLEND", cutoff),
                _ => ("OPAQUE", cutoff),
            };
        if (Float(info, ["_Surface"]) is { } surface)
        {
            if (surface == 0f) return ("OPAQUE", cutoff);
            return Float(info, ["_AlphaClip"]) == 1f ? ("MASK", cutoff) : ("BLEND", cutoff);
        }
        return ("OPAQUE", cutoff);
    }
}
