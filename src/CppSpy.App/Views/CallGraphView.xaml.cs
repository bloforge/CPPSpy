using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core.Analysis;

namespace CppSpy.App.Views;

public sealed record CallGraphRow(string Relation, int Level, string Address, string Name, ulong Addr);

public partial class CallGraphView : UserControl
{
    public CallGraphView(ulong root, CallGraphResult result, string note)
    {
        InitializeComponent();
        var rows = result.Nodes.Select(node => new CallGraphRow(
            node.Addr == root ? "selected" : node.Depth < 0 ? "called by" : "calls",
            Math.Abs(node.Depth),
            "0x" + node.Addr.ToString("X"),
            node.Name,
            node.Addr)).ToList();
        Grid.ItemsSource = rows;
        int callers = rows.Count(row => row.Relation == "called by");
        int callees = rows.Count(row => row.Relation == "calls");
        CountText.Text = $"{callees:N0} callee{(callees == 1 ? "" : "s")} and {callers:N0} caller{(callers == 1 ? "" : "s")}. {note}";
    }

    public event Action<ulong>? Navigate;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is CallGraphRow row) Navigate?.Invoke(row.Addr);
    }
}
