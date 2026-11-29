using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core;

namespace CppSpy.App.Views;

public sealed record XRefRow(ulong Addr, string AddrText, string Kind, string Where);

public partial class XRefPanel : UserControl
{
    public XRefPanel() => InitializeComponent();

    public event Action<ulong>? Navigate;

    public void Clear()
    {
        Title.Text = "Cross-references";
        ToList.ItemsSource = FromList.ItemsSource = null;
        ToHeader.Text = "Referenced from (0)";
        FromHeader.Text = "References (0)";
    }

    public void Show(BinaryImage image, string title, IEnumerable<XRef> referencesTo, IEnumerable<XRef> referencesFrom)
    {
        Title.Text = title;

        var toRows = referencesTo.OrderBy(x => x.Src).Select(x => new XRefRow(
            x.Src, x.Src.ToString("X8"), x.Kind.ToString(), image.Describe(x.Src) ?? "")).ToList();
        var fromRows = referencesFrom.OrderBy(x => x.Src).ThenBy(x => x.Dst).Select(x => new XRefRow(
            x.Dst, x.Dst.ToString("X8"), x.Kind.ToString(), image.Describe(x.Dst) ?? "")).ToList();

        ToList.ItemsSource = toRows;
        FromList.ItemsSource = fromRows;
        ToHeader.Text = $"Referenced from ({toRows.Count:N0})";
        FromHeader.Text = $"References ({fromRows.Count:N0})";
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListView { SelectedItem: XRefRow row }) Navigate?.Invoke(row.Addr);
    }
}
