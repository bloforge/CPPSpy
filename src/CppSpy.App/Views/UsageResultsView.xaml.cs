using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Views;

public sealed record UsageRow(string Kind, string Address, string Caller, ulong Site);

public partial class UsageResultsView : UserControl
{
    public UsageResultsView(BinaryImage image, string subject, IReadOnlyList<Use> uses, string note)
    {
        InitializeComponent();
        var rows = uses.Select(use => new UsageRow(
            use.Kind.ToString().ToLowerInvariant(),
            "0x" + use.Site.ToString("X"),
            image.FunctionAt(use.Site) is { } function ? function.DisplayName : "(no function)",
            use.Site)).ToList();
        Grid.ItemsSource = rows;
        int functions = uses.Select(u => u.Function).Distinct().Count();
        CountText.Text = rows.Count == 0
            ? $"No uses of {subject} were found."
            : $"{rows.Count:N0} use{(rows.Count == 1 ? "" : "s")} of {subject} in {functions:N0} function{(functions == 1 ? "" : "s")}";
        NoteText.Text = note;
    }

    public event Action<ulong>? Navigate;

    private void OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (Grid.SelectedItem is UsageRow row) Navigate?.Invoke(row.Site);
    }
}
