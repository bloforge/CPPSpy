using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core;

namespace CppSpy.App.Views;

public sealed record SymbolRow(string Name, string Demangled, string Library, string Plt, string Got,
                               string Address, string Size, string Kind, ulong Target);

public partial class SymbolsView : UserControl
{
    private readonly List<SymbolRow> _imports, _exports;

    public SymbolsView(BinaryImage image)
    {
        InitializeComponent();
        string Hex(ulong value) => value == 0 ? "" : value.ToString("X8");

        _imports = image.Imports.Select(symbol => new SymbolRow(
            symbol.Name, symbol.Demangled ?? "", symbol.Library ?? "(unknown)", Hex(symbol.PltAddr), Hex(symbol.GotAddr), "", "", symbol.Kind.ToString(),
            symbol.PltAddr != 0 ? symbol.PltAddr : symbol.GotAddr)).ToList();
        _exports = image.Exports.Select(exportSymbol => new SymbolRow(
            exportSymbol.Name, exportSymbol.Demangled ?? "", "", "", "", Hex(exportSymbol.Addr), exportSymbol.Size.ToString(), exportSymbol.Kind.ToString(), exportSymbol.Addr)).ToList();

        ImportsTab.Header = $"Imports ({_imports.Count:N0})";
        ExportsTab.Header = $"Exports ({_exports.Count:N0})";
        Apply();
    }

    public event Action<ulong>? Navigate;

    private void Apply()
    {
        string query = Filter.Text.Trim();
        bool Match(SymbolRow row) => query.Length == 0 || row.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
            || row.Demangled.Contains(query, StringComparison.OrdinalIgnoreCase) || row.Library.Contains(query, StringComparison.OrdinalIgnoreCase);
        ImportsGrid.ItemsSource = _imports.Where(Match).ToList();
        ExportsGrid.ItemsSource = _exports.Where(Match).ToList();
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Apply();

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid { SelectedItem: SymbolRow { Target: not 0 } row }) Navigate?.Invoke(row.Target);
    }
}
