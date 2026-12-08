using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class TagManagerViewer : IAssetViewer
{
    public bool CanShow(AssetRow row) => row.TypeName == "TagManager";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var read = await Task.Run(() => TagManagerReader.Read(context.Row.Serialized, context.Row.Object));
        return read.IsOk
            ? Result<FrameworkElement>.Ok(Box(Describe(read.Value!)))
            : Result<FrameworkElement>.Fail(read.Error!);
    }

    private static string Describe(TagManagerReader.Info manager)
    {
        var lines = new List<string> { $"tags: {manager.Tags.Count:N0}" };
        lines.AddRange(manager.Tags.Select(tag => "  " + Name(tag)));
        lines.Add($"layers: {manager.Layers.Count:N0}");
        for (int i = 0; i < manager.Layers.Count; i++)
        {
            if (manager.Layers[i].Length > 0) lines.Add($"  {i,2}  {manager.Layers[i]}");
        }
        lines.Add($"sorting layers: {manager.SortingLayers.Count:N0}");
        lines.AddRange(manager.SortingLayers.Select(layer => "  " + Name(layer)));
        if (manager.RenderingLayers.Count > 0)
        {
            lines.Add($"rendering layers: {manager.RenderingLayers.Count:N0}");
            lines.AddRange(manager.RenderingLayers.Select(layer => "  " + Name(layer)));
        }
        return string.Join('\n', lines);
    }

    private static string Name(string text) => text.Length == 0 ? "(empty)" : text;

    private static TextBox Box(string text) => new()
    {
        Text = text,
        IsReadOnly = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Consolas"),
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Margin = new Thickness(8),
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
}
