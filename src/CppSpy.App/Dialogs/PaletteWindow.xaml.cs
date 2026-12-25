using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CppSpy.App.Services;

namespace CppSpy.App.Dialogs;

public sealed record PaletteItem(string Title, string? Detail, NodeStyle.Badge Badge, object? Tag)
{
    public string Letter => Badge.Letter;
    public Brush Fill => Badge.Fill;
    public bool HasBadge => Badge.Letter.Length > 0;
}

public partial class PaletteWindow : Window
{
    private readonly Func<string, IReadOnlyList<PaletteItem>> _query;
    private readonly Action<PaletteItem> _invoke;
    private readonly bool _showAllWhenEmpty;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(110) };
    private bool _closing;
    private bool _acceptWhenShown;
    private int _generation;
    private int _shown;

    public PaletteWindow(Window owner, string placeholder, Func<string, IReadOnlyList<PaletteItem>> query, Action<PaletteItem> invoke, bool showAllWhenEmpty = false)
    {
        InitializeComponent();
        Owner = owner;
        _query = query;
        _invoke = invoke;
        _showAllWhenEmpty = showAllWhenEmpty;
        Left = owner.Left + (owner.ActualWidth - Width) / 2;
        Top = owner.Top + 90;
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
        Loaded += (_, _) => { Query.Focus(); if (_showAllWhenEmpty) Refresh(); };
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private async void Refresh()
    {
        string text = Query.Text.Trim();
        int generation = ++_generation;
        if (text.Length == 0 && !_showAllWhenEmpty)
        {
            Show(Array.Empty<PaletteItem>());
            return;
        }
        var items = await Task.Run(() => _query(text));
        if (generation == _generation && !_closing) Show(items);
    }

    private void Show(IReadOnlyList<PaletteItem> items)
    {
        _shown = _generation;
        Results.ItemsSource = items;
        Results.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (items.Count > 0) Results.SelectedIndex = 0;
        if (!_acceptWhenShown) return;
        _acceptWhenShown = false;
        Accept();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: CloseOnce(); e.Handled = true; break;
            case Key.Down: Move(1); e.Handled = true; break;
            case Key.Up: Move(-1); e.Handled = true; break;
            case Key.PageDown: Move(10); e.Handled = true; break;
            case Key.PageUp: Move(-10); e.Handled = true; break;
            case Key.Enter: Accept(); e.Handled = true; break;
        }
    }

    private void Move(int delta)
    {
        if (Results.Items.Count == 0) return;
        Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + delta, 0, Results.Items.Count - 1);
        Results.ScrollIntoView(Results.SelectedItem);
    }

    private void Accept()
    {
        if (_debounce.IsEnabled || _shown != _generation)
        {
            _acceptWhenShown = true;
            if (_debounce.IsEnabled) { _debounce.Stop(); Refresh(); }
            return;
        }
        if (Results.SelectedItem is not PaletteItem item) return;
        CloseOnce();
        _invoke(item);
    }

    private void OnDouble(object sender, MouseButtonEventArgs e) => Accept();
    private void OnDeactivated(object? sender, EventArgs e) => CloseOnce();

    private void CloseOnce()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }
}
