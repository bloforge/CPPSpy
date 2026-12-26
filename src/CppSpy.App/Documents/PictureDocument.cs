using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.App.AssetViews;
using CppSpy.Core.Assets;

namespace CppSpy.App.Documents;

public sealed class PictureDocument : DockPanel, IDocumentView
{
    private readonly List<AssetRow> _rows;
    private readonly AssetCatalog _catalog;
    private readonly TextBlock _position = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ContentControl _host = new();
    private readonly Button _previous;
    private readonly Button _next;
    private int _index;
    private int _generation;

    public PictureDocument(AssetRow row, IReadOnlyList<AssetRow> shown, AssetCatalog catalog)
    {
        _catalog = catalog;
        _rows = shown.Where(item => ReferenceEquals(item, row) || TextureImage.CanDecode(item.TypeName)).ToList();
        _index = _rows.FindIndex(item => ReferenceEquals(item, row));
        if (_index < 0)
        {
            _rows.Clear();
            _rows.Add(row);
            _index = 0;
        }
        Key = $"picture:{row.File}:{row.Object.PathId}";
        Title = row.Name;
        Focusable = true;
        MouseDown += (_, _) => Focus();
        PreviewKeyDown += OnKeyDown;
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        _previous = ToolButton("previous", () => Move(-1));
        _next = ToolButton("next", () => Move(1));
        toolbar.Children.Add(_previous);
        toolbar.Children.Add(_next);
        toolbar.Children.Add(_position);
        DockPanel.SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);
        Children.Add(_host);
        ShowCurrent();
    }

    public string Key { get; }

    public string Title { get; }

    public void RefreshContent()
    {
    }

    private static Button ToolButton(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case System.Windows.Input.Key.Left:
            case System.Windows.Input.Key.PageUp:
                Move(-1);
                break;
            case System.Windows.Input.Key.Right:
            case System.Windows.Input.Key.PageDown:
                Move(1);
                break;
            case System.Windows.Input.Key.Home:
                Move(-_index);
                break;
            case System.Windows.Input.Key.End:
                Move(_rows.Count - 1 - _index);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Move(int step)
    {
        int next = _index + step;
        if (next < 0 || next >= _rows.Count || step == 0) return;
        _index = next;
        ShowCurrent();
    }

    private async void ShowCurrent()
    {
        int generation = ++_generation;
        var row = _rows[_index];
        _position.Text = $"{row.Name}    {_index + 1} of {_rows.Count}";
        _previous.IsEnabled = _index > 0;
        _next.IsEnabled = _index < _rows.Count - 1;
        var catalog = _catalog;
        var loaded = await Task.Run(() => TexturePicture.Decode(row, catalog.Streams));
        if (generation != _generation) return;
        if (!loaded.IsOk)
        {
            _host.Content = new TextBlock { Text = loaded.Error, Margin = new Thickness(8) };
            return;
        }
        var data = loaded.Value!;
        var bitmap = await Task.Run(() => TexturePicture.Render(data, TextureChannel.Color, PictureMode.AsIs));
        if (generation != _generation) return;
        _host.Content = new PictureView(data, bitmap, (layer, mip) => Task.Run(() => TexturePicture.Decode(row, catalog.Streams, layer, mip)));
        Focus();
    }
}
