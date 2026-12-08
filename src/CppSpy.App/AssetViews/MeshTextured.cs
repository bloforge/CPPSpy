using System.Windows.Media;
using System.Windows.Media.Media3D;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class MeshTextured
{
    public static Result<Model3DGroup> Build(MeshReader.MeshData mesh, RendererUse use, AssetCatalog catalog, RendererIndex index) =>
        Result<Model3DGroup>.Ok(MeshModel.Textured(mesh, Materials(use, catalog, index), System.Numerics.Matrix4x4.Identity));

    public static IReadOnlyList<SubMaterial?> Materials(RendererUse use, AssetCatalog catalog, RendererIndex index)
    {
        var images = new Dictionary<string, ImageSource?>(StringComparer.Ordinal);
        var subs = new List<SubMaterial?>(use.Materials.Count);
        foreach (var material in use.Materials) subs.Add(material is null ? null : Describe(material, catalog, index, images));
        return subs;
    }

    private static SubMaterial? Describe(AssetRow material, AssetCatalog catalog, RendererIndex index, Dictionary<string, ImageSource?> images)
    {
        var read = MaterialReader.Read(material.Serialized, material.Object);
        if (!read.IsOk) return null;
        var slot = MaterialTexture.Choose(read.Value!.Textures);
        if (slot is null) return null;
        var texture = index.RowFor(material, slot.Texture);
        if (texture is null || texture.TypeName != "Texture2D") return null;
        string key = RendererIndex.RowKey(texture);
        if (!images.TryGetValue(key, out var image))
        {
            var picture = TexturePicture.Decode(texture, catalog.Streams);
            image = picture.IsOk ? TexturePicture.Render(picture.Value!, TextureChannel.Color, PictureMode.AsIs) : null;
            images[key] = image;
        }
        return image is null ? null : new SubMaterial(image, slot.Scale.X, slot.Scale.Y, slot.Offset.X, slot.Offset.Y);
    }
}
