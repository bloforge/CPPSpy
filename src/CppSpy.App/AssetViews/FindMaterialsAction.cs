using System.IO;
using System.Windows;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class FindMaterialsAction : IAssetAction
{
    private const int MaxListed = 50;

    public string Header => "find materials using this texture";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1 && rows[0].TypeName == "Texture2D";

    public async Task RunAsync(AssetActionContext context)
    {
        var texture = context.Rows[0];
        string name = texture.Name.Length > 0 ? texture.Name : $"texture {texture.Object.PathId}";
        context.Status($"searching materials for {name}...");
        var materials = await Task.Run(() => MaterialUsage.Find(context.Catalog, texture));
        context.Status($"found {materials.Count:N0} materials for {name}");
        string text = materials.Count == 0 ? $"no loaded material uses {name}" : Describe(materials);
        MessageBox.Show(context.Owner, text, "Materials using texture", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string Describe(IReadOnlyList<AssetRow> materials)
    {
        var lines = materials.Take(MaxListed).Select(material =>
            $"{(material.Name.Length > 0 ? material.Name : $"material {material.Object.PathId}")}  ({Path.GetFileName(material.File)})");
        string text = string.Join('\n', lines);
        return materials.Count > MaxListed ? text + $"\n... {materials.Count - MaxListed:N0} more" : text;
    }
}
