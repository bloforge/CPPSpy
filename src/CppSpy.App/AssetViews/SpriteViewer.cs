using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class SpriteViewer : IAssetViewer
{
    private const int MaxPreviewSide = 8192;
    private const int ListWidth = 220;

    public bool CanShow(AssetRow row) => row.TypeName == "Sprite";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var loaded = await Task.Run(() => Load(context));
        if (!loaded.IsOk) return Result<FrameworkElement>.Fail(loaded.Error!);
        return Result<FrameworkElement>.Ok(Build(loaded.Value!, context.Select));
    }

    private static Result<SpriteView> Load(AssetViewContext context)
    {
        var sprite = SpriteImage.ReadSprite(context.Row);
        if (!sprite.IsOk) return Result<SpriteView>.Fail(sprite.Error!);
        var cut = SpriteImage.Decode(context.Catalog, context.Row);
        if (!cut.IsOk) return Result<SpriteView>.Fail(cut.Error!);
        var texture = SpriteImage.FindTexture(context.Catalog, context.Row, sprite.Value!.Texture);
        IReadOnlyList<AssetRow> others = texture.IsOk
            ? SpriteImage.SpritesOn(context.Catalog, texture.Value!).Where(row => row.Object != context.Row.Object || !ReferenceEquals(row.Serialized, context.Row.Serialized)).ToList()
            : [];
        var value = sprite.Value!;
        var picture = ToBitmap(cut.Value!);
        IReadOnlyList<IReadOnlyList<Point>> polygons = value.Outline
            .Select(polygon => (IReadOnlyList<Point>)polygon.Select(point => OutlinePoint(point, value, cut.Value!.Height)).ToList())
            .ToList();
        return Result<SpriteView>.Ok(new SpriteView(picture, Details(value, cut.Value!, texture.IsOk ? texture.Value!.Name : null), polygons, others));
    }

    private static Point OutlinePoint((float X, float Y) point, SpriteInfo sprite, int height)
    {
        double x = point.X * sprite.PixelsToUnits + sprite.Pivot.X * sprite.Rect.Width;
        double y = height - (point.Y * sprite.PixelsToUnits + sprite.Pivot.Y * sprite.Rect.Height);
        return new Point(x, y);
    }

    private static string Details(SpriteInfo sprite, DecodedTexture image, string? textureName)
    {
        var parts = new List<string>
        {
            $"{image.Width} x {image.Height} px",
            $"pivot {sprite.Pivot.X:0.###}, {sprite.Pivot.Y:0.###}",
            $"{sprite.PixelsToUnits:0.###} pixels per unit",
            sprite.IsTightMesh ? "tight mesh" : "full rect mesh",
        };
        if (sprite.IsPacked) parts.Add($"packed, rotation {sprite.PackingRotation}");
        if (textureName is not null) parts.Add($"texture {textureName}");
        return string.Join("   ", parts);
    }

    private static BitmapSource ToBitmap(DecodedTexture image)
    {
        var bgra = image.Rgba;
        for (int i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, bgra, image.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    private static FrameworkElement Build(SpriteView view, Action<AssetRow> select)
    {
        var picture = new Canvas { Width = view.Picture.PixelWidth, Height = view.Picture.PixelHeight };
        picture.Children.Add(new Image { Source = view.Picture, Width = view.Picture.PixelWidth, Height = view.Picture.PixelHeight });
        foreach (var polygon in view.Outline)
            picture.Children.Add(new Polygon { Points = new PointCollection(polygon), Stroke = Brushes.Lime, StrokeThickness = 1 });
        var viewer = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = picture, Margin = new Thickness(4) };

        var list = new ListBox { ItemsSource = view.Others, DisplayMemberPath = nameof(AssetRow.Name), Width = ListWidth };
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is AssetRow row) select(row);
        };
        var header = new TextBlock { Text = $"sprites on this texture ({view.Others.Count})", Margin = new Thickness(4) };
        DockPanel.SetDock(header, Dock.Top);
        var listPanel = new DockPanel();
        listPanel.Children.Add(header);
        listPanel.Children.Add(list);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var details = new TextBlock { Text = view.Details, Margin = new Thickness(6, 4, 6, 4), TextWrapping = TextWrapping.Wrap };
        Grid.SetColumnSpan(details, 2);
        grid.Children.Add(details);
        Grid.SetRow(viewer, 1);
        grid.Children.Add(viewer);
        Grid.SetRow(listPanel, 1);
        Grid.SetColumn(listPanel, 1);
        grid.Children.Add(listPanel);
        return grid;
    }

    private sealed record SpriteView(BitmapSource Picture, string Details, IReadOnlyList<IReadOnlyList<Point>> Outline, IReadOnlyList<AssetRow> Others);
}
