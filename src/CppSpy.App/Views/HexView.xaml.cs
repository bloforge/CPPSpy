using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using CppSpy.App.ViewModels;
using CppSpy.Core;

namespace CppSpy.App.Views;

public partial class HexView : UserControl
{
    private readonly BinaryImage _image;
    private HexRowList _rows;

    public HexView(BinaryImage image)
    {
        InitializeComponent();
        _image = image;
        _rows = new HexRowList(image);
        List.ItemsSource = _rows;
    }

    public event Action<long>? OffsetSelected;

    public event Action<long>? PatchRequested;

    public void GoToOffset(long offset)
    {
        if (_rows.Count == 0) return;
        int index = (int)Math.Clamp(offset / HexRowList.BytesPerRow, 0, _rows.Count - 1);
        var row = _rows[index];
        List.SelectedItem = row;

        List.ScrollIntoView(_rows[Math.Min(index + 8, _rows.Count - 1)]);
        List.ScrollIntoView(row);
        OffsetSelected?.Invoke(offset);
    }

    public void Refresh()
    {
        long? selected = (List.SelectedItem as HexRow)?.Offset;
        _rows = new HexRowList(_image);
        List.ItemsSource = _rows;
        if (selected is { } offset) GoToOffset(offset);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (List.SelectedItem is HexRow row) OffsetSelected?.Invoke(row.Offset);
    }

    private void OnPatch(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is HexRow row) PatchRequested?.Invoke(row.Offset);
    }

    private void OnCopyRow(object sender, RoutedEventArgs e)
    {
        if (List.SelectedItem is not HexRow row) return;
        try { Clipboard.SetText(row.Text); }
        catch (ExternalException)
        {
        }
    }
}
