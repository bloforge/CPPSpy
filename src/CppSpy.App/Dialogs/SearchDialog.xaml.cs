using System.Collections.ObjectModel;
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
    private CancellationTokenSource _scan = new();

    public SearchDialog(Window owner, Workspace workspace, Action<ulong> navigate)
    {
        InitializeComponent();
        Owner = owner;
        _ws = workspace;
        _navigate = navigate;
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await RunAsync(); };
        _ws.SearchIndexed += OnIndexed;
        Closed += (_, _) => { _ws.SearchIndexed -= OnIndexed; _debounce.Stop(); _scan.Cancel(); };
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
            : "ready. type 3+ characters for substring search; double-click a result to jump to it";
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e) { _debounce.Stop(); _debounce.Start(); }
    private void OnKindChanged(object sender, RoutedEventArgs e) => _debounce.Start();

    private async Task RunAsync()
    {
        _scan.Cancel();
        _scan = new CancellationTokenSource();
        var token = _scan.Token;
        if (_ws.Search is not { } index) { Results.ItemsSource = null; return; }
        string query = Query.Text;
        var kinds = new HashSet<HitKind>();
        if (KSymbols.IsChecked == true) kinds.Add(HitKind.Symbol);
        if (KStrings.IsChecked == true) kinds.Add(HitKind.String);
        if (KComments.IsChecked == true) kinds.Add(HitKind.Comment);
        bool instructions = KInsns.IsChecked == true && _ws.Image.IsArm64;
        if ((kinds.Count == 0 && !instructions) || query.Trim().Length == 0) { Results.ItemsSource = null; UpdateStatus(); return; }

        var hits = kinds.Count == 0 ? new List<SearchHit>() : await Task.Run(() => index.Search(query, kinds, MaxHits));
        if (token.IsCancellationRequested) return;

        var image = _ws.Image;
        var rows = new ObservableCollection<SearchRow>(hits.Select(hit => Row(image, hit)));
        Results.ItemsSource = rows;
        if (instructions && rows.Count < MaxHits)
        {
            Status.Text = $"{rows.Count:N0} match(es), searching instructions...";
            int remaining = MaxHits - rows.Count;
            try
            {
                var found = await Task.Run(() => InstructionSearch.Find(image, query, remaining, token), token);
                if (token.IsCancellationRequested) return;
                foreach (var hit in found) rows.Add(Row(image, hit));
            }
            catch (OperationCanceledException) { return; }
        }
        Status.Text = rows.Count >= MaxHits ? "first 1,000 matches shown; refine the query" : $"{rows.Count:N0} match(es)";
    }

    private static SearchRow Row(BinaryImage image, SearchHit hit) =>
        new(hit.Kind.ToString(), hit.Addr, hit.Addr == 0 ? "" : hit.Addr.ToString("X8"), image.Describe(hit.Addr) ?? "", hit.Text);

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
