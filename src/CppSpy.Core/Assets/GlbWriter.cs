using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CppSpy.Core.Assets;

public static class GlbWriter
{
    private const uint Magic = 0x46546C67;
    private const uint GltfVersion = 2;
    private const uint JsonChunkType = 0x4E4F534A;
    private const uint BinChunkType = 0x004E4942;
    private const int ComponentUnsignedShort = 5123;
    private const int ComponentUnsignedInt = 5125;
    private const int ComponentFloat = 5126;
    private const long MaxFileBytes = int.MaxValue - 1024;
    private const string TextureTransform = "KHR_texture_transform";

    private sealed record Accessor(int View, int ComponentType, int Count, string Type, float[]? Min, float[]? Max);

    private sealed record PrimitiveAccessors(int Position, int? Normal, int? Uv, int Indices, int? Joints, int? Weights);

    private sealed class Blob
    {
        private readonly MemoryStream _stream = new();

        public List<(int Offset, int Length)> Views { get; } = [];

        public List<Accessor> Accessors { get; } = [];

        public int View(ReadOnlySpan<byte> bytes)
        {
            Align();
            Views.Add(((int)_stream.Length, bytes.Length));
            _stream.Write(bytes);
            return Views.Count - 1;
        }

        public int Add(int view, int componentType, int count, string type, float[]? min, float[]? max)
        {
            Accessors.Add(new Accessor(view, componentType, count, type, min, max));
            return Accessors.Count - 1;
        }

        public byte[] Bytes()
        {
            Align();
            return _stream.ToArray();
        }

        private void Align()
        {
            while (_stream.Length % 4 != 0) _stream.WriteByte(0);
        }
    }

    public static Result<byte[]> Write(GltfScene scene)
    {
        var error = Validate(scene);
        if (error is not null) return Result<byte[]>.Fail(error);
        var blob = new Blob();
        var imageViews = scene.Images.Select(image => blob.View(image.Png)).ToArray();
        var shared = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        var primitives = scene.Meshes.Select(mesh => mesh.Primitives.Select(primitive => WritePrimitive(blob, shared, primitive)).ToArray()).ToArray();
        var skinAccessors = scene.Skins.Select(skin => WriteSkin(blob, skin)).ToArray();
        var bin = blob.Bytes();
        var json = Json(scene, blob, imageViews, primitives, skinAccessors, bin.Length);
        return Result<byte[]>.Ok(Container(json, bin));
    }

    private static string? Validate(GltfScene scene)
    {
        if (scene.Nodes.Count == 0) return "scene has no nodes";
        if (scene.Roots.Count == 0) return "scene has no root nodes";
        long bytes = 0;
        foreach (var image in scene.Images)
        {
            if (image.Png.Length == 0) return $"image {image.Name} is empty";
            bytes += image.Png.Length;
        }
        foreach (var mesh in scene.Meshes)
        {
            if (mesh.Primitives.Count == 0) return $"mesh {mesh.Name} has no primitives";
            foreach (var primitive in mesh.Primitives)
            {
                var primitiveError = ValidatePrimitive(primitive, scene.Materials.Count);
                if (primitiveError is not null) return $"mesh {mesh.Name}: {primitiveError}";
                bytes += (long)primitive.Positions.Length * 4 + (long)(primitive.Normals?.Length ?? 0) * 4 + (long)(primitive.Uvs?.Length ?? 0) * 4
                    + (long)primitive.Indices.Length * 4 + (long)(primitive.Joints?.Length ?? 0) * 2 + (long)(primitive.Weights?.Length ?? 0) * 4;
            }
        }
        foreach (var material in scene.Materials)
        {
            foreach (var texture in new[] { material.BaseColorTexture, material.EmissiveTexture, material.NormalTexture })
                if (texture is { } reference && (reference.Image < 0 || reference.Image >= scene.Images.Count)) return $"material {material.Name} points to a missing image";
        }
        foreach (var root in scene.Roots)
            if (root < 0 || root >= scene.Nodes.Count) return "scene root is out of range";
        foreach (var skin in scene.Skins)
        {
            if (skin.Joints.Count == 0) return "skin has no joints";
            if (skin.Joints.Any(joint => joint < 0 || joint >= scene.Nodes.Count)) return "skin joint is out of range";
            if (skin.Skeleton is { } skeleton && (skeleton < 0 || skeleton >= scene.Nodes.Count)) return "skin skeleton is out of range";
            if (skin.InverseBindMatrices.Length != skin.Joints.Count * 16) return "skin inverse bind matrices do not match its joints";
        }
        foreach (var node in scene.Nodes)
        {
            if (node.Mesh is { } mesh && (mesh < 0 || mesh >= scene.Meshes.Count)) return $"node {node.Name} points to a missing mesh";
            if (node.Skin is { } skin && (skin < 0 || skin >= scene.Skins.Count)) return $"node {node.Name} points to a missing skin";
            if (node.Children.Any(child => child < 0 || child >= scene.Nodes.Count)) return $"node {node.Name} has a missing child";
            if (node.Skin is { } skinOf && node.Mesh is { } meshOf)
            {
                var primitives = scene.Meshes[meshOf].Primitives;
                if (primitives.Any(primitive => primitive.Joints is null)) return $"node {node.Name} is skinned but its mesh has no bone weights";
                if (primitives.Any(primitive => primitive.Joints!.Any(joint => joint >= scene.Skins[skinOf].Joints.Count)))
                    return $"node {node.Name} uses a bone index outside its skin";
            }
        }
        return bytes > MaxFileBytes ? "scene is too large for one glb file" : null;
    }

    private static string? ValidatePrimitive(GltfScene.Primitive primitive, int materialCount)
    {
        if (primitive.Positions.Length == 0 || primitive.Positions.Length % 3 != 0) return "positions are not xyz triples";
        int vertexCount = primitive.Positions.Length / 3;
        if (primitive.Normals is { } normals && normals.Length != primitive.Positions.Length) return "normal count does not match the vertex count";
        if (primitive.Uvs is { } uvs && uvs.Length != vertexCount * 2) return "uv count does not match the vertex count";
        if (primitive.Joints is { } joints && joints.Length != vertexCount * 4) return "joint count does not match the vertex count";
        if (primitive.Weights is { } weights && weights.Length != vertexCount * 4) return "weight count does not match the vertex count";
        if (primitive.Indices.Length < 3 || primitive.Indices.Length % 3 != 0) return "index count is not a list of triangles";
        if (primitive.Indices.Any(index => index >= vertexCount)) return "index is out of range of the vertices";
        if (primitive.Material is { } material && (material < 0 || material >= materialCount)) return "primitive points to a missing material";
        return null;
    }

    private static PrimitiveAccessors WritePrimitive(Blob blob, Dictionary<object, int> shared, GltfScene.Primitive primitive)
    {
        int count = primitive.Positions.Length / 3;
        int position = Shared(blob, shared, primitive.Positions, () =>
        {
            var positions = MirrorX(primitive.Positions);
            var (min, max) = Bounds(positions);
            return blob.Add(blob.View(MemoryMarshal.AsBytes(positions.AsSpan())), ComponentFloat, count, "VEC3", min, max);
        });
        int? normal = primitive.Normals is { } normals
            ? Shared(blob, shared, normals, () => blob.Add(blob.View(MemoryMarshal.AsBytes(MirrorX(normals).AsSpan())), ComponentFloat, count, "VEC3", null, null))
            : null;
        int? uv = primitive.Uvs is { } uvs
            ? Shared(blob, shared, uvs, () => blob.Add(blob.View(MemoryMarshal.AsBytes(FlipV(uvs).AsSpan())), ComponentFloat, count, "VEC2", null, null))
            : null;
        int? joints = primitive.Joints is { } jointIndices
            ? Shared(blob, shared, jointIndices, () => blob.Add(blob.View(MemoryMarshal.AsBytes(jointIndices.AsSpan())), ComponentUnsignedShort, count, "VEC4", null, null))
            : null;
        int? weights = primitive.Weights is { } weightValues
            ? Shared(blob, shared, weightValues, () => blob.Add(blob.View(MemoryMarshal.AsBytes(weightValues.AsSpan())), ComponentFloat, count, "VEC4", null, null))
            : null;
        return new PrimitiveAccessors(position, normal, uv, WriteIndices(blob, ReverseWinding(primitive.Indices)), joints, weights);
    }

    private static int Shared(Blob blob, Dictionary<object, int> shared, object source, Func<int> make)
    {
        if (shared.TryGetValue(source, out int existing)) return existing;
        int accessor = make();
        shared[source] = accessor;
        return accessor;
    }

    private static (int Ibm, int? Skeleton, List<int> Joints) WriteSkin(Blob blob, GltfScene.Skin skin)
    {
        int view = blob.View(MemoryMarshal.AsBytes(skin.InverseBindMatrices.AsSpan()));
        int ibm = blob.Add(view, ComponentFloat, skin.Joints.Count, "MAT4", null, null);
        return (ibm, skin.Skeleton, skin.Joints.ToList());
    }

    private static int WriteIndices(Blob blob, uint[] indices)
    {
        if (indices.Max() <= ushort.MaxValue)
        {
            var small = indices.Select(index => (ushort)index).ToArray();
            return blob.Add(blob.View(MemoryMarshal.AsBytes(small.AsSpan())), ComponentUnsignedShort, small.Length, "SCALAR", null, null);
        }
        return blob.Add(blob.View(MemoryMarshal.AsBytes(indices.AsSpan())), ComponentUnsignedInt, indices.Length, "SCALAR", null, null);
    }

    private static float[] MirrorX(float[] values)
    {
        var result = (float[])values.Clone();
        for (int i = 0; i < result.Length; i += 3) result[i] = -result[i];
        return result;
    }

    private static float[] FlipV(float[] uvs)
    {
        var result = (float[])uvs.Clone();
        for (int i = 1; i < result.Length; i += 2) result[i] = 1 - result[i];
        return result;
    }

    private static uint[] ReverseWinding(uint[] indices)
    {
        var result = (uint[])indices.Clone();
        for (int i = 0; i + 2 < result.Length; i += 3) (result[i + 1], result[i + 2]) = (result[i + 2], result[i + 1]);
        return result;
    }

    private static (float[] Min, float[] Max) Bounds(float[] positions)
    {
        var min = new float[] { float.MaxValue, float.MaxValue, float.MaxValue };
        var max = new float[] { float.MinValue, float.MinValue, float.MinValue };
        for (int i = 0; i < positions.Length; i++)
        {
            min[i % 3] = Math.Min(min[i % 3], positions[i]);
            max[i % 3] = Math.Max(max[i % 3], positions[i]);
        }
        return (min, max);
    }

    private static byte[] Json(GltfScene scene, Blob blob, int[] imageViews, PrimitiveAccessors[][] primitives,
        (int Ibm, int? Skeleton, List<int> Joints)[] skins, int binLength)
    {
        var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteStartObject("asset");
            w.WriteString("version", "2.0");
            w.WriteString("generator", "CPPSpy");
            w.WriteEndObject();
            if (scene.Materials.Any(UsesTransform))
            {
                w.WriteStartArray("extensionsUsed");
                w.WriteStringValue(TextureTransform);
                w.WriteEndArray();
            }
            w.WriteNumber("scene", 0);
            w.WriteStartArray("scenes");
            w.WriteStartObject();
            WriteIntArray(w, "nodes", scene.Roots);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteStartArray("nodes");
            foreach (var node in scene.Nodes) WriteNode(w, node);
            w.WriteEndArray();
            if (scene.Meshes.Count > 0) WriteMeshes(w, scene.Meshes, primitives);
            if (scene.Skins.Count > 0) WriteSkins(w, skins);
            if (scene.Materials.Count > 0) WriteMaterials(w, scene.Materials);
            if (scene.Images.Count > 0) WriteImages(w, scene.Images, imageViews);
            if (blob.Accessors.Count > 0) WriteAccessors(w, blob.Accessors);
            if (blob.Views.Count > 0) WriteViews(w, blob.Views, binLength);
            w.WriteEndObject();
        }
        var bytes = stream.ToArray();
        int padding = (4 - bytes.Length % 4) % 4;
        return bytes.Concat(Enumerable.Repeat((byte)' ', padding)).ToArray();
    }

    private static bool UsesTransform(GltfScene.Material material) =>
        new[] { material.BaseColorTexture, material.EmissiveTexture, material.NormalTexture }.Any(texture => texture is { } reference && IsTransformed(reference));

    private static bool IsTransformed(GltfScene.TextureRef reference) =>
        reference.Scale != Vector2.One || reference.Offset != Vector2.Zero;

    private static void WriteIntArray(Utf8JsonWriter w, string name, IEnumerable<int> values)
    {
        w.WriteStartArray(name);
        foreach (var value in values) w.WriteNumberValue(value);
        w.WriteEndArray();
    }

    private static void WriteNumbers(Utf8JsonWriter w, string name, params float[] values)
    {
        w.WriteStartArray(name);
        foreach (var value in values) w.WriteNumberValue(value);
        w.WriteEndArray();
    }

    private static void WriteNode(Utf8JsonWriter w, GltfScene.Node node)
    {
        w.WriteStartObject();
        w.WriteString("name", node.Name);
        WriteNumbers(w, "translation", -node.Translation.X, node.Translation.Y, node.Translation.Z);
        WriteNumbers(w, "rotation", node.Rotation.X, -node.Rotation.Y, -node.Rotation.Z, node.Rotation.W);
        WriteNumbers(w, "scale", node.Scale.X, node.Scale.Y, node.Scale.Z);
        if (node.Mesh is { } mesh) w.WriteNumber("mesh", mesh);
        if (node.Skin is { } skin) w.WriteNumber("skin", skin);
        if (node.Children.Count > 0) WriteIntArray(w, "children", node.Children);
        w.WriteEndObject();
    }

    private static void WriteMeshes(Utf8JsonWriter w, IReadOnlyList<GltfScene.Mesh> meshes, PrimitiveAccessors[][] accessors)
    {
        w.WriteStartArray("meshes");
        for (int m = 0; m < meshes.Count; m++)
        {
            w.WriteStartObject();
            w.WriteString("name", meshes[m].Name);
            w.WriteStartArray("primitives");
            for (int p = 0; p < meshes[m].Primitives.Count; p++) WritePrimitiveJson(w, meshes[m].Primitives[p], accessors[m][p]);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WritePrimitiveJson(Utf8JsonWriter w, GltfScene.Primitive primitive, PrimitiveAccessors accessors)
    {
        w.WriteStartObject();
        w.WriteStartObject("attributes");
        w.WriteNumber("POSITION", accessors.Position);
        if (accessors.Normal is { } normal) w.WriteNumber("NORMAL", normal);
        if (accessors.Uv is { } uv) w.WriteNumber("TEXCOORD_0", uv);
        if (accessors.Joints is { } joints) w.WriteNumber("JOINTS_0", joints);
        if (accessors.Weights is { } weights) w.WriteNumber("WEIGHTS_0", weights);
        w.WriteEndObject();
        w.WriteNumber("indices", accessors.Indices);
        if (primitive.Material is { } material) w.WriteNumber("material", material);
        w.WriteEndObject();
    }

    private static void WriteSkins(Utf8JsonWriter w, (int Ibm, int? Skeleton, List<int> Joints)[] skins)
    {
        w.WriteStartArray("skins");
        foreach (var (ibm, skeleton, joints) in skins)
        {
            w.WriteStartObject();
            w.WriteNumber("inverseBindMatrices", ibm);
            if (skeleton is { } root) w.WriteNumber("skeleton", root);
            WriteIntArray(w, "joints", joints);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteTextureRef(Utf8JsonWriter w, string name, GltfScene.TextureRef reference)
    {
        w.WriteStartObject(name);
        w.WriteNumber("index", reference.Image);
        if (IsTransformed(reference))
        {
            w.WriteStartObject("extensions");
            w.WriteStartObject(TextureTransform);
            WriteNumbers(w, "offset", reference.Offset.X, reference.Offset.Y);
            WriteNumbers(w, "scale", reference.Scale.X, reference.Scale.Y);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        w.WriteEndObject();
    }

    private static void WriteMaterials(Utf8JsonWriter w, IReadOnlyList<GltfScene.Material> materials)
    {
        w.WriteStartArray("materials");
        foreach (var material in materials)
        {
            w.WriteStartObject();
            w.WriteString("name", material.Name);
            w.WriteStartObject("pbrMetallicRoughness");
            WriteNumbers(w, "baseColorFactor", material.BaseColor.X, material.BaseColor.Y, material.BaseColor.Z, material.BaseColor.W);
            if (material.BaseColorTexture is { } baseColor) WriteTextureRef(w, "baseColorTexture", baseColor);
            w.WriteNumber("metallicFactor", material.Metallic);
            w.WriteNumber("roughnessFactor", material.Roughness);
            w.WriteEndObject();
            if (material.NormalTexture is { } normal) WriteTextureRef(w, "normalTexture", normal);
            WriteNumbers(w, "emissiveFactor", material.Emissive.X, material.Emissive.Y, material.Emissive.Z);
            if (material.EmissiveTexture is { } emissive) WriteTextureRef(w, "emissiveTexture", emissive);
            w.WriteString("alphaMode", material.AlphaMode);
            if (material.AlphaMode == "MASK") w.WriteNumber("alphaCutoff", material.AlphaCutoff);
            w.WriteBoolean("doubleSided", material.DoubleSided);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteImages(Utf8JsonWriter w, IReadOnlyList<GltfScene.Image> images, int[] views)
    {
        w.WriteStartArray("textures");
        for (int i = 0; i < images.Count; i++)
        {
            w.WriteStartObject();
            w.WriteNumber("source", i);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("images");
        for (int i = 0; i < images.Count; i++)
        {
            w.WriteStartObject();
            w.WriteString("name", images[i].Name);
            w.WriteString("mimeType", "image/png");
            w.WriteNumber("bufferView", views[i]);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteAccessors(Utf8JsonWriter w, IReadOnlyList<Accessor> accessors)
    {
        w.WriteStartArray("accessors");
        foreach (var accessor in accessors)
        {
            w.WriteStartObject();
            w.WriteNumber("bufferView", accessor.View);
            w.WriteNumber("componentType", accessor.ComponentType);
            w.WriteNumber("count", accessor.Count);
            w.WriteString("type", accessor.Type);
            if (accessor.Min is { } min) WriteNumbers(w, "min", min);
            if (accessor.Max is { } max) WriteNumbers(w, "max", max);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteViews(Utf8JsonWriter w, IReadOnlyList<(int Offset, int Length)> views, int binLength)
    {
        w.WriteStartArray("bufferViews");
        foreach (var (offset, length) in views)
        {
            w.WriteStartObject();
            w.WriteNumber("buffer", 0);
            w.WriteNumber("byteOffset", offset);
            w.WriteNumber("byteLength", length);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartArray("buffers");
        w.WriteStartObject();
        w.WriteNumber("byteLength", binLength);
        w.WriteEndObject();
        w.WriteEndArray();
    }

    private static byte[] Container(byte[] json, byte[] bin)
    {
        int binChunk = bin.Length > 0 ? 8 + bin.Length : 0;
        var output = new byte[12 + 8 + json.Length + binChunk];
        var span = output.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], GltfVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], (uint)output.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)json.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], JsonChunkType);
        json.CopyTo(output, 20);
        if (bin.Length == 0) return output;
        int binStart = 20 + json.Length;
        BinaryPrimitives.WriteUInt32LittleEndian(span[binStart..], (uint)bin.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[(binStart + 4)..], BinChunkType);
        bin.CopyTo(output, binStart + 8);
        return output;
    }
}
