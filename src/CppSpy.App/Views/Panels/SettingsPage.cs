using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public class SettingsPage : UserControl
{
    private string _query = "";

    public MainWindow Host { get; set; } = null!;

    public int Filter(string query)
    {
        _query = query.Trim();
        return Body is { } body ? Layout(body) : 0;
    }

    protected virtual bool CardEnabled(Border card) => true;

    private bool Searching => _query.Length > 0;

    private StackPanel? Body => (Content as ScrollViewer)?.Content as StackPanel;

    private int Layout(StackPanel body)
    {
        int matches = 0;
        FrameworkElement? header = null;
        foreach (var child in body.Children.OfType<FrameworkElement>())
        {
            if (Is(child, "PanelSection"))
            {
                child.Visibility = Visibility.Collapsed;
                header = child;
            }
            else if (Is(child, "PanelTitle"))
            {
                child.Visibility = Visibility.Visible;
            }
            else if (child is Border card && Is(card, "PanelCard"))
            {
                int shown = LayoutCard(card);
                matches += shown;
                bool visible = CardEnabled(card) && (!Searching || shown > 0);
                card.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (visible && header is not null) header.Visibility = Visibility.Visible;
            }
            else
            {
                child.Visibility = Searching ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        return matches;
    }

    private int LayoutCard(Border card)
    {
        if (card.Child is not Panel panel) return 0;
        int shown = 0;
        foreach (var child in panel.Children.OfType<FrameworkElement>())
        {
            if (child is Border row && Is(row, "PanelRow"))
            {
                bool match = !Searching || (RowLabel(row) ?? "").Contains(_query, StringComparison.OrdinalIgnoreCase);
                row.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
                if (match) shown++;
            }
            else
            {
                child.Visibility = Searching ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        return shown;
    }

    private static string? RowLabel(DependencyObject node)
    {
        if (node is TextBlock text && Is(text, "PanelRowLabel")) return text.Text;
        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (RowLabel(child) is { } label) return label;
        }
        return null;
    }

    protected static void SetSelected(Button button, bool selected, string selectedKey = ThemePalette.AccentKey)
    {
        button.SetResourceReference(Control.BorderBrushProperty, selected ? selectedKey : ThemePalette.ControlBorderKey);
        button.BorderThickness = new Thickness(selected ? 2 : 1);
    }

    private static bool Is(FrameworkElement element, string key) =>
        element.Style is { } style && ReferenceEquals(style, Application.Current.TryFindResource(key));
}
