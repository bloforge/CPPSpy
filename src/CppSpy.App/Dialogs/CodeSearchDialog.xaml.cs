using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.Dialogs;

public sealed record CodeSearchRow(string Method, ulong Addr, string AddrText, string LineText, string Text);

public partial class CodeSearchDialog : Window
{
    private readonly Il2CppProgram _program;
    private readonly MethodDecompiler _decompiler;
    private readonly Action<ulong> _navigate;
    private CancellationTokenSource? _scan;

    public CodeSearchDialog(Window owner, Il2CppProgram program, MethodDecompiler decompiler, Action<ulong> navigate)
    {
        InitializeComponent();
        Owner = owner;
        _program = program;
        _decompiler = decompiler;
        _navigate = navigate;
        Closed += (_, _) => _scan?.Cancel();
        Loaded += (_, _) => Query.Focus();
    }

    private async void OnSearch(object sender, RoutedEventArgs e) => await RunAsync();

    private void OnCancel(object sender, RoutedEventArgs e) => _scan?.Cancel();

    private async Task RunAsync()
    {
        string query = Query.Text.Trim();
        if (query.Length == 0) { Status.Text = "type text to search for"; return; }
        _scan?.Cancel();
        var scan = new CancellationTokenSource();
        _scan = scan;
        SearchButton.IsEnabled = false;
        CancelButton.IsEnabled = true;
        Results.ItemsSource = null;
        var progress = new Progress<string>(text => { if (_scan == scan) Status.Text = text; });
        try
        {
            var result = await Task.Run(() => CodeTextIndex.Search(_decompiler, query, progress, scan.Token), scan.Token);
            if (scan != _scan) return;
            Results.ItemsSource = result.Hits.Select(Row).ToList();
            Status.Text = Summary(result);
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

    private CodeSearchRow Row(CodeTextHit hit)
    {
        var method = _program.Methods[hit.Method];
        return new CodeSearchRow(_program.MethodDisplay(method), method.Address, method.Address.ToString("X8"), hit.Line.ToString(), hit.Text);
    }

    private static string Summary(CodeTextSearch result)
    {
        string matches = $"{result.Hits.Count:N0} match(es) in {result.MethodsScanned:N0} methods";
        string failed = result.MethodsFailed > 0 ? $", {result.MethodsFailed:N0} could not be decompiled" : "";
        string capped = result.Capped ? $"; first {CodeTextIndex.MaxHits:N0} matches shown, refine the query" : "";
        return matches + failed + capped;
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e) => Go();

    private void OnResultsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Go(); e.Handled = true; }
    }

    private void Go()
    {
        if (Results.SelectedItem is CodeSearchRow { Addr: not 0 } row) _navigate(row.Addr);
    }
}
