using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.App.Views;

public sealed record XRefRow(ulong Addr, string AddrText, string Kind, string Where);

public partial class XRefPanel : UserControl
{
    private readonly HashSet<XRefKind> _kinds = new() { XRefKind.Call, XRefKind.Jump, XRefKind.Data };
    private BinaryImage? _image;
    private List<XRef> _referencesTo = new();
    private List<XRef> _referencesFrom = new();

    public XRefPanel() => InitializeComponent();

    public event Action<ulong>? Navigate;

    public void Clear()
    {
        _image = null;
        _referencesTo = new();
        _referencesFrom = new();
        Title.Text = "Cross-references";
        ToList.ItemsSource = FromList.ItemsSource = null;
        ToHeader.Text = "Referenced from (0)";
        FromHeader.Text = "References (0)";
    }

    public void Show(BinaryImage image, string title, IEnumerable<XRef> referencesTo, IEnumerable<XRef> referencesFrom)
    {
        _image = image;
        _referencesTo = referencesTo.ToList();
        _referencesFrom = referencesFrom.ToList();
        Title.Text = title;
        Render();
    }

    private void Render()
    {
        if (_image is not { } image) return;

        var toRefs = XRefFilter.Keep(_referencesTo, _kinds).OrderBy(x => x.Src).ToList();
        var fromRefs = XRefFilter.Keep(_referencesFrom, _kinds).OrderBy(x => x.Src).ThenBy(x => x.Dst).ToList();
        var toRows = toRefs.Select(x => new XRefRow(
            x.Src, x.Src.ToString("X8"), x.Kind.ToString(), image.Describe(x.Src) ?? "")).ToList();
        var fromRows = fromRefs.Select(x => new XRefRow(
            x.Dst, x.Dst.ToString("X8"), x.Kind.ToString(), image.Describe(x.Dst) ?? "")).ToList();

        ToList.ItemsSource = toRows;
        FromList.ItemsSource = fromRows;
        ToHeader.Text = $"Referenced from ({toRows.Count:N0} of {_referencesTo.Count:N0})";
        FromHeader.Text = $"References ({fromRows.Count:N0} of {_referencesFrom.Count:N0})";
    }

    private void OnKindChecked(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string name }) return;
        var kind = Enum.Parse<XRefKind>(name);
        if (((ToggleButton)sender).IsChecked == true) _kinds.Add(kind);
        else _kinds.Remove(kind);
        Render();
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListView { SelectedItem: XRefRow row }) Navigate?.Invoke(row.Addr);
    }

    private void OnRowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not ListView { SelectedItem: XRefRow row }) return;
        Navigate?.Invoke(row.Addr);
        e.Handled = true;
    }
}
