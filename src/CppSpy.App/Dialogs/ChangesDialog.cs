using System.Windows;
using System.Windows.Controls;
using CppSpy.Core.Assets;

namespace CppSpy.App.Dialogs;

public sealed class ChangesDialog : Window
{
    private readonly Func<IReadOnlyList<AssetEditSession.AssetChange>> _changes;
    private readonly Action<AssetRow> _undo;
    private readonly Action _undoAll;
    private readonly Action<AssetRow> _open;
    private readonly DataGrid _grid = new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = true,
        SelectionMode = DataGridSelectionMode.Extended,
        Margin = new Thickness(8),
    };

    public ChangesDialog(Window owner, Func<IReadOnlyList<AssetEditSession.AssetChange>> changes, Action<AssetRow> undo, Action undoAll, Action<AssetRow> open)
    {
        _changes = changes;
        _undo = undo;
        _undoAll = undoAll;
        _open = open;
        Owner = owner;
        Title = "Pending changes";
        Width = 720;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _grid.Columns.Add(new DataGridTextColumn { Header = "object", Binding = new System.Windows.Data.Binding("Row.Name"), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "type", Binding = new System.Windows.Data.Binding("Row.TypeName"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "change", Binding = new System.Windows.Data.Binding("Kind"), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        _grid.Columns.Add(new DataGridTextColumn { Header = "size before", Binding = new System.Windows.Data.Binding("Before") });
        _grid.Columns.Add(new DataGridTextColumn { Header = "size after", Binding = new System.Windows.Data.Binding("After") });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
        buttons.Children.Add(MakeButton("undo selected", (_, _) => UndoSelected()));
        buttons.Children.Add(MakeButton("undo all", (_, _) => { _undoAll(); Refresh(); }));
        buttons.Children.Add(MakeButton("open object", (_, _) => OpenSelected()));
        buttons.Children.Add(MakeButton("close", (_, _) => Close()));

        var layout = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(_grid);
        Content = layout;
        Loaded += (_, _) => Refresh();
    }

    private static Button MakeButton(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(4, 0, 0, 0) };
        button.Click += click;
        return button;
    }

    private void Refresh()
    {
        var changes = _changes();
        _grid.ItemsSource = changes;
        Title = $"Pending changes ({changes.Count:N0})";
    }

    private void UndoSelected()
    {
        var selected = _grid.SelectedItems.Cast<AssetEditSession.AssetChange>().ToList();
        foreach (var change in selected) _undo(change.Row);
        Refresh();
    }

    private void OpenSelected()
    {
        if (_grid.SelectedItem is not AssetEditSession.AssetChange change) return;
        _open(change.Row);
        Close();
    }
}
