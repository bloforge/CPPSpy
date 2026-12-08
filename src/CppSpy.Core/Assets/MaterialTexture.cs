namespace CppSpy.Core.Assets;

public static class MaterialTexture
{
    private static readonly string[] PreferredNames = ["_MainTex", "_BaseMap"];

    public static MaterialReader.TexEnv? Choose(IReadOnlyList<MaterialReader.TexEnv> textures)
    {
        foreach (var name in PreferredNames)
        {
            if (textures.FirstOrDefault(slot => slot.Name == name && slot.Texture.PathId != 0) is { } preferred) return preferred;
        }
        return textures.FirstOrDefault(slot => slot.Texture.PathId != 0);
    }
}
