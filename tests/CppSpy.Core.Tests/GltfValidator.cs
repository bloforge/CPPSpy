using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace CppSpy.Core.Tests;

internal static class GltfValidator
{
    private static readonly Dictionary<string, int> Components = new()
    {
        ["SCALAR"] = 1,
        ["VEC2"] = 2,
        ["VEC3"] = 3,
        ["VEC4"] = 4,
        ["MAT4"] = 16,
    };

    private static readonly Dictionary<int, int> ComponentSizes = new()
    {
        [5120] = 1,
        [5121] = 1,
        [5122] = 2,
        [5123] = 2,
        [5125] = 4,
        [5126] = 4,
    };

    private static readonly HashSet<string> AlphaModes = ["OPAQUE", "MASK", "BLEND"];

    public static List<string> Check(byte[] glb)
    {
        var errors = new List<string>();
        if (glb.Length < 20) return ["file is shorter than the glb header"];
        if (Encoding.ASCII.GetString(glb, 0, 4) != "glTF") errors.Add("magic is not glTF");
        if (BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(4)) != 2) errors.Add("version is not 2");
        if (BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(8)) != glb.Length) errors.Add("header length does not match the file length");
        if (glb.Length % 4 != 0) errors.Add("file length is not a multiple of 4");
        int jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        if (BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(16)) != 0x4E4F534A) return [.. errors, "first chunk is not JSON"];
        if (jsonLength % 4 != 0 || 20 + jsonLength > glb.Length) return [.. errors, "JSON chunk length is not padded or runs past the file"];
        if (glb[20 + jsonLength - 1] != (byte)' ' && glb[20 + jsonLength - 1] != (byte)'}') errors.Add("JSON chunk is not padded with spaces");
        byte[] bin = [];
        int binStart = 20 + jsonLength;
        if (binStart < glb.Length)
        {
            if (glb.Length - binStart < 8) return [.. errors, "trailing bytes after the JSON chunk"];
            int binLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(binStart));
            if (BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(binStart + 4)) != 0x004E4942) return [.. errors, "second chunk is not BIN"];
            if (binLength % 4 != 0 || binStart + 8 + binLength != glb.Length) return [.. errors, "BIN chunk length is not padded or does not end the file"];
            bin = glb.AsSpan(binStart + 8, binLength).ToArray();
        }
        using var document = JsonDocument.Parse(glb.AsMemory(20, jsonLength));
        errors.AddRange(CheckDocument(document.RootElement, bin));
        return errors;
    }

    private static List<string> CheckDocument(JsonElement root, byte[] bin)
    {
        var errors = new List<string>();
        if (!root.TryGetProperty("asset", out var asset) || asset.GetProperty("version").GetString() != "2.0") errors.Add("asset.version must be 2.0");
        var buffers = Array(root, "buffers");
        if (buffers.Count > 0)
        {
            if (buffers[0].GetProperty("byteLength").GetInt64() != bin.Length) errors.Add("buffer byteLength does not match the BIN chunk");
        }
        else if (bin.Length > 0) errors.Add("BIN chunk without a buffer");
        var views = Array(root, "bufferViews");
        foreach (var (view, i) in views.Select((view, i) => (view, i)))
        {
            long offset = view.GetProperty("byteOffset").GetInt64();
            long length = view.GetProperty("byteLength").GetInt64();
            if (offset % 4 != 0) errors.Add($"bufferView {i} byteOffset {offset} is not 4-aligned");
            if (offset < 0 || length < 0 || offset + length > bin.Length) errors.Add($"bufferView {i} runs past the buffer");
        }
        var accessors = Array(root, "accessors");
        foreach (var (accessor, i) in accessors.Select((accessor, i) => (accessor, i)))
            errors.AddRange(CheckAccessor(accessor, i, views, bin));
        var nodes = Array(root, "nodes");
        var parents = new int[nodes.Count];
        for (int n = 0; n < nodes.Count; n++)
        {
            foreach (var child in nodes[n].TryGetProperty("children", out var children) ? children.EnumerateArray() : Enumerable.Empty<JsonElement>())
            {
                int c = child.GetInt32();
                if (c < 0 || c >= nodes.Count) errors.Add($"node {n} child {c} is out of range");
                else if (++parents[c] > 1) errors.Add($"node {c} has more than one parent");
            }
            if (nodes[n].TryGetProperty("rotation", out var rotation))
            {
                var q = rotation.EnumerateArray().Select(v => v.GetDouble()).ToArray();
                if (q.Length != 4 || Math.Abs(Math.Sqrt(q.Sum(v => v * v)) - 1) > 1e-3) errors.Add($"node {n} rotation is not a unit quaternion");
            }
            if (nodes[n].TryGetProperty("mesh", out var mesh) && (mesh.GetInt32() < 0 || mesh.GetInt32() >= Array(root, "meshes").Count))
                errors.Add($"node {n} mesh index is out of range");
            if (nodes[n].TryGetProperty("skin", out var skin) && (skin.GetInt32() < 0 || skin.GetInt32() >= Array(root, "skins").Count))
                errors.Add($"node {n} skin index is out of range");
        }
        var meshes = Array(root, "meshes");
        foreach (var mesh in meshes)
            foreach (var primitive in mesh.GetProperty("primitives").EnumerateArray())
                errors.AddRange(CheckPrimitive(primitive, accessors, nodes.Count));
        var materials = Array(root, "materials");
        var textures = Array(root, "textures");
        var images = Array(root, "images");
        foreach (var material in materials)
        {
            if (material.TryGetProperty("alphaMode", out var mode) && !AlphaModes.Contains(mode.GetString()!)) errors.Add("material alphaMode is not valid");
            var pbr = material.GetProperty("pbrMetallicRoughness");
            if (pbr.GetProperty("baseColorFactor").GetArrayLength() != 4) errors.Add("baseColorFactor must have 4 values");
            foreach (var slot in new[] { pbr.TryGetProperty("baseColorTexture", out var b) ? b : default, material.TryGetProperty("normalTexture", out var n) ? n : default, material.TryGetProperty("emissiveTexture", out var e) ? e : default })
            {
                if (slot.ValueKind != JsonValueKind.Object) continue;
                int index = slot.GetProperty("index").GetInt32();
                if (index < 0 || index >= textures.Count) errors.Add("material texture index is out of range");
            }
        }
        foreach (var texture in textures)
        {
            int source = texture.GetProperty("source").GetInt32();
            if (source < 0 || source >= images.Count) errors.Add("texture source is out of range");
        }
        foreach (var image in images)
        {
            if (image.GetProperty("mimeType").GetString() != "image/png") errors.Add("image mimeType is not image/png");
            int view = image.GetProperty("bufferView").GetInt32();
            if (view < 0 || view >= views.Count) errors.Add("image bufferView is out of range");
            else
            {
                long offset = views[view].GetProperty("byteOffset").GetInt64();
                long length = views[view].GetProperty("byteLength").GetInt64();
                if (length < 8 || offset + 8 > bin.Length || bin[offset] != 0x89 || bin[offset + 1] != 0x50) errors.Add("image bytes are not a png");
            }
        }
        foreach (var skin in Array(root, "skins"))
        {
            int ibm = skin.GetProperty("inverseBindMatrices").GetInt32();
            int joints = skin.GetProperty("joints").GetArrayLength();
            if (ibm < 0 || ibm >= accessors.Count) errors.Add("skin inverseBindMatrices is out of range");
            else if (accessors[ibm].GetProperty("type").GetString() != "MAT4" || accessors[ibm].GetProperty("count").GetInt32() != joints)
                errors.Add("skin inverseBindMatrices must be MAT4 with one entry per joint");
            foreach (var joint in skin.GetProperty("joints").EnumerateArray())
                if (joint.GetInt32() < 0 || joint.GetInt32() >= nodes.Count) errors.Add("skin joint is out of range");
        }
        bool listed = root.TryGetProperty("extensionsUsed", out var used) && used.EnumerateArray().Any(v => v.GetString() == "KHR_texture_transform");
        if (!listed && materials.Any(m => m.ToString().Contains("KHR_texture_transform"))) errors.Add("KHR_texture_transform is used but not listed in extensionsUsed");
        if (root.TryGetProperty("scene", out var scene) && scene.GetInt32() is var sceneIndex && (sceneIndex < 0 || sceneIndex >= Array(root, "scenes").Count)) errors.Add("scene index is out of range");
        return errors;
    }

    private static List<string> CheckAccessor(JsonElement accessor, int index, IReadOnlyList<JsonElement> views, byte[] bin)
    {
        var errors = new List<string>();
        int view = accessor.GetProperty("bufferView").GetInt32();
        int componentType = accessor.GetProperty("componentType").GetInt32();
        string type = accessor.GetProperty("type").GetString()!;
        int count = accessor.GetProperty("count").GetInt32();
        if (!ComponentSizes.TryGetValue(componentType, out int size)) return [$"accessor {index} component type {componentType} is not valid"];
        if (!Components.TryGetValue(type, out int width)) return [$"accessor {index} type {type} is not valid"];
        if (count <= 0) errors.Add($"accessor {index} has no elements");
        if (view < 0 || view >= views.Count) return [.. errors, $"accessor {index} bufferView is out of range"];
        long viewOffset = views[view].GetProperty("byteOffset").GetInt64();
        long viewLength = views[view].GetProperty("byteLength").GetInt64();
        long stride = (long)size * width;
        if (viewOffset % size != 0) errors.Add($"accessor {index} is not aligned to its component size");
        if (count > 0 && stride * count > viewLength) errors.Add($"accessor {index} runs past its bufferView");
        if (accessor.TryGetProperty("min", out var min) && min.GetArrayLength() != width) errors.Add($"accessor {index} min has the wrong length");
        if (accessor.TryGetProperty("max", out var max) && max.GetArrayLength() != width) errors.Add($"accessor {index} max has the wrong length");
        if (type == "VEC3" && componentType == 5126 && count > 0 && viewOffset + stride * count <= bin.Length && accessor.TryGetProperty("min", out var mn) && accessor.TryGetProperty("max", out var mx))
        {
            for (int c = 0; c < 3; c++)
            {
                float low = float.MaxValue, high = float.MinValue;
                for (int e = 0; e < count; e++)
                {
                    float v = BitConverter.ToSingle(bin, (int)(viewOffset + stride * e + c * 4));
                    low = Math.Min(low, v);
                    high = Math.Max(high, v);
                }
                if (Math.Abs(low - mn[c].GetSingle()) > 1e-4f || Math.Abs(high - mx[c].GetSingle()) > 1e-4f)
                    errors.Add($"accessor {index} min or max does not match its data on axis {c}");
                if (mn[c].GetSingle() > mx[c].GetSingle()) errors.Add($"accessor {index} min is above max");
            }
        }
        return errors;
    }

    private static List<string> CheckPrimitive(JsonElement primitive, IReadOnlyList<JsonElement> accessors, int nodeCount)
    {
        var errors = new List<string>();
        var attributes = primitive.GetProperty("attributes");
        if (!attributes.TryGetProperty("POSITION", out var position)) return ["primitive has no POSITION"];
        int vertices = accessors[position.GetInt32()].GetProperty("count").GetInt32();
        foreach (var attribute in attributes.EnumerateObject())
        {
            int accessor = attribute.Value.GetInt32();
            if (accessor < 0 || accessor >= accessors.Count) errors.Add($"attribute {attribute.Name} index is out of range");
            else if (accessors[accessor].GetProperty("count").GetInt32() != vertices) errors.Add($"attribute {attribute.Name} count does not match POSITION");
        }
        int indices = primitive.GetProperty("indices").GetInt32();
        if (indices < 0 || indices >= accessors.Count) return [.. errors, "primitive indices accessor is out of range"];
        int count = accessors[indices].GetProperty("count").GetInt32();
        if (count % 3 != 0) errors.Add("primitive index count is not a multiple of 3");
        if (primitive.TryGetProperty("mode", out var mode) && mode.GetInt32() != 4) errors.Add("primitive mode is not triangles");
        return errors;
    }

    private static List<JsonElement> Array(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) ? value.EnumerateArray().ToList() : [];
}
