using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.App.Services;

namespace CppSpy.App.Controls;

public sealed class PaneHost : Grid
{
    public bool Stacked { get; set; }

    public void SetPanes(IReadOnlyList<(string Title, UIElement Content)> panes)
    {
        Children.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        if (panes.Count == 0) return;

        UIElement Wrap((string Title, UIElement Content) pane)
        {
            var dock = new DockPanel();
            var header = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(10, 3, 10, 3) };
            header.SetResourceReference(Border.BorderBrushProperty, ThemePalette.ControlKey);
            header.Child = new TextBlock { Text = pane.Title, FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.7 };
            DockPanel.SetDock(header, Dock.Top);
            dock.Children.Add(header);
            Detach(pane.Content);
            dock.Children.Add(pane.Content);
            return dock;
        }

        void Place(UIElement element, int row, int column)
        {
            SetRow(element, row);
            SetColumn(element, column);
            Children.Add(element);
        }

        GridSplitter VSplit(int columnIndex, int row, int rowSpan = 1)
        {
            var splitter = new GridSplitter
            {
                Width = 5,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            };
            SetColumn(splitter, columnIndex);
            SetRow(splitter, row);
            SetRowSpan(splitter, rowSpan);
            return splitter;
        }

        GridSplitter HSplit(int row, int splitColumn, int colSpan = 1)
        {
            var splitter = new GridSplitter
            {
                Height = 5,
                VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = Brushes.Transparent,
                ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            };
            SetRow(splitter, row);
            SetColumn(splitter, splitColumn);
            SetColumnSpan(splitter, colSpan);
            return splitter;
        }

        var star = new GridLength(1, GridUnitType.Star);
        switch (panes.Count)
        {
            case 1:
                RowDefinitions.Add(new RowDefinition { Height = star });
                ColumnDefinitions.Add(new ColumnDefinition { Width = star });
                Place(Wrap(panes[0]), 0, 0);
                break;
            case 2 when Stacked:
                ColumnDefinitions.Add(new ColumnDefinition { Width = star });
                RowDefinitions.Add(new RowDefinition { Height = star, MinHeight = 80 });
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                RowDefinitions.Add(new RowDefinition { Height = star, MinHeight = 80 });
                Place(Wrap(panes[0]), 0, 0);
                Children.Add(HSplit(1, 0));
                Place(Wrap(panes[1]), 2, 0);
                break;
            case 2:
                RowDefinitions.Add(new RowDefinition { Height = star });
                ColumnDefinitions.Add(new ColumnDefinition { Width = star, MinWidth = 160 });
                ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ColumnDefinitions.Add(new ColumnDefinition { Width = star, MinWidth = 160 });
                Place(Wrap(panes[0]), 0, 0);
                Children.Add(VSplit(1, 0));
                Place(Wrap(panes[1]), 0, 2);
                break;
            default:

                ColumnDefinitions.Add(new ColumnDefinition { Width = star, MinWidth = 160 });
                ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                ColumnDefinitions.Add(new ColumnDefinition { Width = star, MinWidth = 160 });
                RowDefinitions.Add(new RowDefinition { Height = star, MinHeight = 80 });
                RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                RowDefinitions.Add(new RowDefinition { Height = star, MinHeight = 80 });
                Place(Wrap(panes[0]), 0, 0);
                Place(Wrap(panes[1]), 0, 2);
                Place(Wrap(panes[2]), 2, 0);
                if (panes.Count > 3) Place(Wrap(panes[3]), 2, 2);
                Children.Add(VSplit(1, 0, 3));
                Children.Add(HSplit(1, 0, 3));
                break;
        }
    }

    private static void Detach(UIElement element)
    {
        var parent = VisualTreeHelper.GetParent(element);
        if (parent is Panel panel) panel.Children.Remove(element);
        else if (parent is Decorator decorator) decorator.Child = null;
        else if (parent is ContentControl contentControl) contentControl.Content = null;
    }
}
