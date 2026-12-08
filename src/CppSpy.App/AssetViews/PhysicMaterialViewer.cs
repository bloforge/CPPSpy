using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class PhysicMaterialViewer : IAssetViewer
{
    public bool CanShow(AssetRow row) => row.TypeName == "PhysicMaterial";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var read = await Task.Run(() => PhysicMaterialReader.Read(context.Row.Serialized, context.Row.Object));
        return read.IsOk
            ? Result<FrameworkElement>.Ok(Box(Describe(read.Value!)))
            : Result<FrameworkElement>.Fail(read.Error!);
    }

    private static string Describe(PhysicMaterialReader.Info material) => string.Join('\n',
        $"name: {(material.Name.Length == 0 ? "(unnamed)" : material.Name)}",
        $"dynamic friction: {Format(material.DynamicFriction)}",
        $"static friction: {Format(material.StaticFriction)}",
        $"bounciness: {Format(material.Bounciness)}",
        $"friction combine: {Combine(material.FrictionCombine)}",
        $"bounce combine: {Combine(material.BounceCombine)}");

    private static string Format(float value) => value.ToString("0.#####", CultureInfo.InvariantCulture);

    private static string Combine(int mode) => mode switch
    {
        0 => "average",
        1 => "minimum",
        2 => "multiply",
        3 => "maximum",
        _ => $"mode {mode}",
    };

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
