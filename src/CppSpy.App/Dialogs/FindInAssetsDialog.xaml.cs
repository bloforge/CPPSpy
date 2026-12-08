using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Dialogs;

public partial class FindInAssetsDialog : Window
{
    private const int MaxLimit = 100000;

    private readonly IReadOnlyList<AssetRow> _rows;
    private readonly Il2CppProgram? _program;
    private readonly Func<AssetSearchHit, bool> _open;
    private CancellationTokenSource? _scan;

    public FindInAssetsDialog(Window owner, IReadOnlyList<AssetRow> rows, Il2CppProgram? program, Func<AssetSearchHit, bool> open, string? initialQuery = null)
    {
        InitializeComponent();
        Owner = owner;
        _rows = rows;
        _program = program;
        _open = open;
        Closed += (_, _) => _scan?.Cancel();
        Loaded += (_, _) =>
        {
            Query.Focus();
            if (initialQuery is null) return;
            Query.Text = initialQuery;
            _ = RunAsync();
        };
        Status.Text = program is null
            ? "no il2cpp metadata is loaded, so scripts are searched as raw bytes"
            : $"{rows.Count:N0} object(s) in the loaded files";
    }

    private async void OnSearch(object sender, RoutedEventArgs e) => await RunAsync();

    private void OnCancel(object sender, RoutedEventArgs e) => _scan?.Cancel();

    private async Task RunAsync()
    {
        string text = Query.Text;
        if (text.Trim().Length == 0) { Status.Text = "type text or bytes to search for"; return; }
        if (!int.TryParse(Limit.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int limit) || limit < 1 || limit > MaxLimit)
        {
            Status.Text = $"result limit must be between 1 and {MaxLimit:N0}";
            return;
        }
        bool hex = HexBox.IsChecked == true;
        _scan?.Cancel();
        var scan = new CancellationTokenSource();
        _scan = scan;
        SearchButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        Results.ItemsSource = null;
        var rows = _rows;
        var program = _program;
        var progress = new Progress<int>(done => { if (_scan == scan) Status.Text = $"searched {done:N0} of {rows.Count:N0} objects..."; });
        try
        {
            var result = await Task.Run(() => AssetSearch.Run(rows, program, text, hex, limit, progress, scan.Token), scan.Token);
            if (scan != _scan) return;
            if (!result.IsOk)
            {
                Status.Text = result.Error!;
                return;
            }
            Results.ItemsSource = result.Value!.Hits;
            Status.Text = Summary(result.Value, limit);
        }
        catch (OperationCanceledException) when (scan.IsCancellationRequested)
        {
            if (scan == _scan) Status.Text = "search cancelled";
        }
        finally
        {
            if (scan == _scan)
            {
                SearchButton.IsEnabled = true;
                CancelButton.IsEnabled = false;
            }
        }
    }

    private static string Summary(AssetSearchResult result, int limit)
    {
        string matches = $"{result.Hits.Count:N0} match(es) in {result.Scanned:N0} objects";
        return result.LimitReached ? matches + $"; first {limit:N0} shown, raise the limit or refine the search" : matches;
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e) => Open();

    private void OnResultsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        Open();
        e.Handled = true;
    }

    private void Open()
    {
        if (Results.SelectedItem is not AssetSearchHit hit) return;
        if (!_open(hit)) Status.Text = $"{hit.File} is not in the loaded files";
    }
}
