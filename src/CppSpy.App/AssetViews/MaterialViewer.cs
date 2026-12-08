using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class MaterialViewer : IAssetViewer
{
    private sealed record Model(MaterialReader.Info Material, string Shader, AssetRow? ShaderRow, IReadOnlyList<AssetRow?> Textures, IReadOnlyList<string> TextureNames);

    public bool CanShow(AssetRow row) => row.TypeName == "Material";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var model = await Task.Run(() => Load(context));
        return model.IsOk
            ? Result<FrameworkElement>.Ok(Build(context, model.Value!))
            : Result<FrameworkElement>.Fail(model.Error!);
    }

    private static Result<Model> Load(AssetViewContext context)
    {
        var read = MaterialReader.Read(context.Row.Serialized, context.Row.Object);
        if (!read.IsOk) return Result<Model>.Fail(read.Error!);
        var material = read.Value!;
        var shaderRow = Resolve(context, material.Shader);
        string shader = Describe(context, material.Shader, shaderRow);
        var textures = material.Textures.Select(texture => Resolve(context, texture.Texture)).ToList();
        var names = material.Textures.Select((texture, i) => Describe(context, texture.Texture, textures[i])).ToList();
        return Result<Model>.Ok(new Model(material, shader, shaderRow, textures, names));
    }

    private static AssetRow? Resolve(AssetViewContext context, ObjectPointer pointer)
    {
        if (pointer.PathId == 0) return null;
        string fileName = FileNameOf(context.Row, pointer.FileId);
        if (fileName.Length == 0) return null;
        return context.Catalog.Rows.FirstOrDefault(candidate =>
            candidate.Object.PathId == pointer.PathId &&
            string.Equals(Path.GetFileName(candidate.File), fileName, StringComparison.OrdinalIgnoreCase));
    }

    private static string FileNameOf(AssetRow row, int fileId)
    {
        if (fileId == 0) return Path.GetFileName(row.File);
        var externals = row.Serialized.Externals;
        return fileId > 0 && fileId <= externals.Count ? Path.GetFileName(externals[fileId - 1]) : string.Empty;
    }

    private static string Describe(AssetViewContext context, ObjectPointer pointer, AssetRow? row)
    {
        if (pointer.PathId == 0) return "none";
        if (row is not null) return row.Name.Length > 0 ? row.Name : $"{row.TypeName} {pointer.PathId}";
        string file = FileNameOf(context.Row, pointer.FileId);
        return file.Length == 0 ? $"path id {pointer.PathId}" : $"path id {pointer.PathId} in {file} (not loaded)";
    }

    private static FrameworkElement Build(AssetViewContext context, Model model)
    {
        var material = model.Material;
        var panel = new StackPanel { Margin = new Thickness(8) };
        panel.Children.Add(Heading(context.Row.Name.Length > 0 ? context.Row.Name : "material"));
        panel.Children.Add(Line("shader:"));
        panel.Children.Add(model.ShaderRow is { } shader ? Link(model.Shader, shader, context.Select) : Text(model.Shader));
        panel.Children.Add(Line($"render queue: {material.RenderQueue:N0}"));
        panel.Children.Add(Line("keywords: " + (material.Keywords.Count == 0 ? "none" : string.Join(", ", material.Keywords))));
        panel.Children.Add(Heading("textures"));
        if (material.Textures.Count == 0) panel.Children.Add(Line("none"));
        for (int i = 0; i < material.Textures.Count; i++)
            panel.Children.Add(TextureLine(material.Textures[i], model.TextureNames[i], model.Textures[i], context.Select));
        panel.Children.Add(Heading("floats"));
        if (material.Floats.Count == 0) panel.Children.Add(Line("none"));
        foreach (var (name, value) in material.Floats) panel.Children.Add(Line($"{name} = {Format(value)}"));
        panel.Children.Add(Heading("integers"));
        if (material.Ints.Count == 0) panel.Children.Add(Line("none"));
        foreach (var (name, value) in material.Ints) panel.Children.Add(Line($"{name} = {value.ToString(CultureInfo.InvariantCulture)}"));
        panel.Children.Add(Heading("colours"));
        if (material.Colors.Count == 0) panel.Children.Add(Line("none"));
        foreach (var (name, color) in material.Colors) panel.Children.Add(ColorLine(name, color));
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static StackPanel TextureLine(MaterialReader.TexEnv texture, string name, AssetRow? row, Action<AssetRow> select)
    {
        var line = new StackPanel { Margin = new Thickness(0, 2, 0, 6) };
        line.Children.Add(Line(texture.Name));
        line.Children.Add(row is null ? Text(name) : Link(name, row, select));
        line.Children.Add(Line($"tiling {Format(texture.Scale.X)}, {Format(texture.Scale.Y)}  offset {Format(texture.Offset.X)}, {Format(texture.Offset.Y)}"));
        return line;
    }

    private static StackPanel ColorLine(string name, Vector4 color)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
        line.Children.Add(new Border
        {
            Width = 16,
            Height = 16,
            Margin = new Thickness(0, 0, 8, 0),
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(ToColor(color)),
        });
        line.Children.Add(Text($"{name} = {Format(color.X)}, {Format(color.Y)}, {Format(color.Z)}, {Format(color.W)}"));
        return line;
    }

    private static Color ToColor(Vector4 color) => Color.FromArgb(ToByte(color.W), ToByte(color.X), ToByte(color.Y), ToByte(color.Z));

    private static byte ToByte(float value) => (byte)Math.Clamp(Math.Round(value * 255f), 0f, 255f);

    private static string Format(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) };

    private static TextBlock Line(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };

    private static TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static Button Link(string text, AssetRow row, Action<AssetRow> select)
    {
        var button = new Button
        {
            Content = text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(0, 2, 0, 2),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        button.Click += (_, _) => select(row);
        return button;
    }
}
