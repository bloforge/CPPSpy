using System.Windows;
using System.Windows.Controls;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Dialogs;

public sealed class FieldNamesDialog : Window
{
    private readonly List<Row> _rows;

    public FieldNamesDialog(Window owner, IReadOnlyList<FieldNameSuggestion> suggestions)
    {
        _rows = suggestions.Select(suggestion => new Row(suggestion)).ToList();
        Owner = owner;
        Title = "Suggested field names";
        Width = 800;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            ItemsSource = _rows,
            Margin = new Thickness(8),
        };
        grid.Columns.Add(new DataGridCheckBoxColumn { Header = "apply", Binding = new System.Windows.Data.Binding("Apply") });
        grid.Columns.Add(new DataGridTextColumn { Header = "type", Binding = new System.Windows.Data.Binding("Suggestion.Owner"), IsReadOnly = true, Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "current", Binding = new System.Windows.Data.Binding("Suggestion.Current"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "suggested", Binding = new System.Windows.Data.Binding("Suggestion.Suggested"), IsReadOnly = true, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
        var apply = new Button { Content = "apply selected", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
        apply.Click += (_, _) =>
        {
            Chosen = _rows.Where(row => row.Apply).Select(row => row.Suggestion).ToList();
            DialogResult = true;
        };
        var cancel = new Button { Content = "cancel", Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        buttons.Children.Add(apply);
        buttons.Children.Add(cancel);

        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(grid);
        Content = root;
    }

    public IReadOnlyList<FieldNameSuggestion> Chosen { get; private set; } = Array.Empty<FieldNameSuggestion>();

    private sealed class Row
    {
        public Row(FieldNameSuggestion suggestion)
        {
            Suggestion = suggestion;
        }

        public FieldNameSuggestion Suggestion { get; }

        public bool Apply { get; set; } = true;
    }
}
