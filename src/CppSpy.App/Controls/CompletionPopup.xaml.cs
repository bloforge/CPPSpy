using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CppSpy.App.Services;
using CppSpy.Core.Explorer;
using CppSpy.Core.Scripting.Completion;

namespace CppSpy.App.Controls;

public partial class CompletionPopup : Popup
{
    private const int PageRows = 9;

    public CompletionPopup() => InitializeComponent();

    public event Action<CompletionItem>? Accepted;

    public CompletionItem? Selected => (List.SelectedItem as Row)?.Item;

    public void Show(IReadOnlyList<CompletionItem> items, Rect place)
    {
        PlacementRectangle = place;
        List.ItemsSource = items.Select(item => new Row(item)).ToList();
        List.SelectedIndex = 0;
        IsOpen = true;
        List.ScrollIntoView(List.SelectedItem);
    }

    public bool HandleKey(Key key)
    {
        switch (key)
        {
            case Key.Down: Move(1); return true;
            case Key.Up: Move(-1); return true;
            case Key.PageDown: Move(PageRows); return true;
            case Key.PageUp: Move(-PageRows); return true;
            case Key.Enter or Key.Tab when Selected is { } item: Accepted?.Invoke(item); return true;
            default: return false;
        }
    }

    private void Move(int delta)
    {
        if (List.Items.Count == 0) return;
        List.SelectedIndex = Math.Clamp(List.SelectedIndex + delta, 0, List.Items.Count - 1);
        List.ScrollIntoView(List.SelectedItem);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => Detail.Text = Selected?.Detail ?? "";

    private void OnClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source || ItemsControl.ContainerFromElement(List, source) is not ListBoxItem { Content: Row row }) return;
        e.Handled = true;
        Accepted?.Invoke(row.Item);
    }

    private sealed record Row(CompletionItem Item)
    {
        public NodeStyle.Badge Badge { get; } = NodeStyle.For(Item.Kind switch
        {
            CompletionKind.Local => NodeKind.Event,
            CompletionKind.Field => NodeKind.Field,
            CompletionKind.Property => NodeKind.Property,
            CompletionKind.Method => NodeKind.Method,
            CompletionKind.Type when Item.Detail.StartsWith("struct ", StringComparison.Ordinal) => NodeKind.Struct,
            CompletionKind.Type when Item.Detail.StartsWith("enum ", StringComparison.Ordinal) => NodeKind.Enum,
            CompletionKind.Type when Item.Detail.StartsWith("interface ", StringComparison.Ordinal) => NodeKind.Interface,
            CompletionKind.Type => NodeKind.Class,
            CompletionKind.Namespace => NodeKind.Namespace,
            _ => NodeKind.Group,
        });
    }
}
