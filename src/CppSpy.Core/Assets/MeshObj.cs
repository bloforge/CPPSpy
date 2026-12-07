using System.Globalization;
using System.Text;

namespace CppSpy.Core.Assets;

public static class MeshObj
{
    public static string Write(MeshReader.MeshData mesh)
    {
        var text = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        string name = mesh.Name.Length == 0 ? "mesh" : string.Concat(mesh.Name.Select(c => char.IsWhiteSpace(c) ? '_' : c));
        text.Append("o ").Append(name).Append('\n');
        int count = mesh.VertexCount;
        for (int v = 0; v < count; v++)
            text.Append("v ")
                .Append(Format(-mesh.Vertices[v * 3], culture)).Append(' ')
                .Append(Format(mesh.Vertices[v * 3 + 1], culture)).Append(' ')
                .Append(Format(mesh.Vertices[v * 3 + 2], culture)).Append('\n');
        if (mesh.Uv is { } uv)
            for (int v = 0; v < count; v++)
                text.Append("vt ").Append(Format(uv[v * 2], culture)).Append(' ').Append(Format(uv[v * 2 + 1], culture)).Append('\n');
        if (mesh.Normals is { } normals)
            for (int v = 0; v < count; v++)
                text.Append("vn ")
                    .Append(Format(-normals[v * 3], culture)).Append(' ')
                    .Append(Format(normals[v * 3 + 1], culture)).Append(' ')
                    .Append(Format(normals[v * 3 + 2], culture)).Append('\n');
        var triangles = mesh.Triangles;
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            text.Append('f');
            foreach (uint index in new[] { triangles[t], triangles[t + 2], triangles[t + 1] })
                text.Append(' ').Append(FaceIndex(index, mesh.Uv is not null, mesh.Normals is not null));
            text.Append('\n');
        }
        return text.ToString();
    }

    private static string FaceIndex(uint index, bool hasUv, bool hasNormal)
    {
        string number = (index + 1).ToString(CultureInfo.InvariantCulture);
        if (hasUv && hasNormal) return $"{number}/{number}/{number}";
        if (hasUv) return $"{number}/{number}";
        if (hasNormal) return $"{number}//{number}";
        return number;
    }

    private static string Format(float value, CultureInfo culture) => value.ToString("R", culture);
}
