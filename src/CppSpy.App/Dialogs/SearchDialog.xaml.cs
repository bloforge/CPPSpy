using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.App.Dialogs;

public sealed record SearchRow(string Kind, ulong Addr, string AddrText, string Where, string Text);

public partial class SearchDialog : Window
{
    private const int MaxHits = 1000;

    private readonly Workspace _ws;
    private readonly Action<ulong> _navigate;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private int _generation;

    public SearchDialog(Window owner, Workspace workspace, Action<ulong> navigate)
    {
        InitializeComponent();
        Owner = owner;
        _ws = workspace;
        _navigate = navigate;
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await RunAsync(); };
        _ws.SearchIndexed += OnIndexed;
        Closed += (_, _) => _ws.SearchIndexed -= OnIndexed;
        Loaded += (_, _) => { Query.Focus(); UpdateStatus(); };
    }

    public void FocusQuery(string? text = null)
    {
        if (text is not null) Query.Text = text;
        Query.Focus();
        Query.SelectAll();
    }

    private void OnIndexed() => Dispatcher.Invoke(async () =>
    {
        try { UpdateStatus(); await RunAsync(); }
        catch (Exception exception) { Status.Text = $"search failed: {exception.Message}"; }
    });

    private void UpdateStatus()
    {
        Status.Text = !_ws.SearchReady ? "building the search index..."
            : !_ws.Search!.InstructionsIndexed ? "ready (instructions not indexed)"
            : "ready. type 3+ characters for substring search; double-click a result to jump to it";
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e) { _debounce.Stop(); _debounce.Start(); }
    private void OnKindChanged(object sender, RoutedEventArgs e) => _debounce.Start();

    private async Task RunAsync()
    {
        if (_ws.Search is not { } index) { Results.ItemsSource = null; return; }
        string query = Query.Text;
        var kinds = new HashSet<HitKind>();
        if (KSymbols.IsChecked == true) kinds.Add(HitKind.Symbol);
        if (KStrings.IsChecked == true) kinds.Add(HitKind.String);
        if (KInsns.IsChecked == true) kinds.Add(HitKind.Instruction);
        if (KComments.IsChecked == true) kinds.Add(HitKind.Comment);
        if (kinds.Count == 0 || query.Trim().Length == 0) { Results.ItemsSource = null; UpdateStatus(); return; }

        int generation = ++_generation;
        var hits = await Task.Run(() => index.Search(query, kinds, MaxHits));
        if (generation != _generation) return;

        var image = _ws.Image;
        Results.ItemsSource = hits.Select(hit => new SearchRow(
            hit.Kind.ToString(), hit.Addr, hit.Addr == 0 ? "" : hit.Addr.ToString("X8"), image.Describe(hit.Addr) ?? "", hit.Text)).ToList();
        Status.Text = hits.Count >= MaxHits ? "first 1,000 matches shown; refine the query" : $"{hits.Count:N0} match(es)";
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e) => Go();

    private void OnResultsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { Go(); e.Handled = true; }
    }

    private void OnQueryKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && Results.Items.Count > 0)
        {
            Results.SelectedIndex = Math.Max(Results.SelectedIndex, 0);
            (Results.ItemContainerGenerator.ContainerFromIndex(Results.SelectedIndex) as ListViewItem)?.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter) { Go(); e.Handled = true; }
        else if (e.Key == Key.Escape) Close();
    }

    private void Go()
    {
        var row = Results.SelectedItem as SearchRow ?? (Results.Items.Count > 0 ? Results.Items[0] as SearchRow : null);
        if (row is { Addr: not 0 }) _navigate(row.Addr);
    }
}
