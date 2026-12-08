using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CppSpy.App.Controls;

public sealed class VirtualWrapPanel : VirtualizingPanel, IScrollInfo
{
    public const double LineStep = 40;

    public static readonly DependencyProperty ItemWidthProperty = DependencyProperty.Register(
        nameof(ItemWidth), typeof(double), typeof(VirtualWrapPanel), new FrameworkPropertyMetadata(136d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty ItemHeightProperty = DependencyProperty.Register(
        nameof(ItemHeight), typeof(double), typeof(VirtualWrapPanel), new FrameworkPropertyMetadata(170d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private Vector _offset;
    private Size _viewport;
    private Size _extent;
    private int _perRow = 1;

    public double ItemWidth
    {
        get => (double)GetValue(ItemWidthProperty);
        set => SetValue(ItemWidthProperty, value);
    }

    public double ItemHeight
    {
        get => (double)GetValue(ItemHeightProperty);
        set => SetValue(ItemHeightProperty, value);
    }

    public ScrollViewer? ScrollOwner { get; set; }

    public bool CanHorizontallyScroll { get; set; }

    public bool CanVerticallyScroll { get; set; } = true;

    public double ExtentWidth => _extent.Width;

    public double ExtentHeight => _extent.Height;

    public double ViewportWidth => _viewport.Width;

    public double ViewportHeight => _viewport.Height;

    public double HorizontalOffset => 0;

    public double VerticalOffset => _offset.Y;

    public void LineUp() => SetVerticalOffset(VerticalOffset - LineStep);

    public void LineDown() => SetVerticalOffset(VerticalOffset + LineStep);

    public void LineLeft() { }

    public void LineRight() { }

    public void PageUp() => SetVerticalOffset(VerticalOffset - _viewport.Height);

    public void PageDown() => SetVerticalOffset(VerticalOffset + _viewport.Height);

    public void PageLeft() { }

    public void PageRight() { }

    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - LineStep * 3);

    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + LineStep * 3);

    public void MouseWheelLeft() { }

    public void MouseWheelRight() { }

    public void SetHorizontalOffset(double offset) { }

    public void SetVerticalOffset(double offset)
    {
        double limit = Math.Max(0, _extent.Height - _viewport.Height);
        _offset.Y = Math.Clamp(double.IsFinite(offset) ? offset : 0, 0, limit);
        InvalidateMeasure();
        ScrollOwner?.InvalidateScrollInfo();
    }

    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        if (visual is UIElement element && InternalChildren.Contains(element))
        {
            int index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(InternalChildren.IndexOf(element), 0));
            if (index >= 0) ShowIndex(index);
        }
        return rectangle;
    }

    public void ShowIndex(int index)
    {
        if (ItemWidth <= 0 || ItemHeight <= 0) return;
        double top = index / _perRow * ItemHeight;
        if (top < _offset.Y) SetVerticalOffset(top);
        else if (top + ItemHeight > _offset.Y + _viewport.Height) SetVerticalOffset(top + ItemHeight - _viewport.Height);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var owner = ItemsControl.GetItemsOwner(this);
        int count = owner?.Items.Count ?? 0;
        double width = double.IsFinite(availableSize.Width) ? availableSize.Width : ItemWidth;
        double height = double.IsFinite(availableSize.Height) ? availableSize.Height : 0;
        _perRow = Math.Max(1, (int)Math.Floor(width / Math.Max(1, ItemWidth)));
        int rows = (count + _perRow - 1) / _perRow;
        _extent = new Size(_perRow * ItemWidth, rows * ItemHeight);
        _viewport = new Size(width, height);
        _offset.Y = Math.Clamp(_offset.Y, 0, Math.Max(0, _extent.Height - _viewport.Height));
        ScrollOwner?.InvalidateScrollInfo();
        if (count == 0 || ItemHeight <= 0)
        {
            RemoveOutside(0, -1);
            return new Size(width, height);
        }
        int firstRow = (int)Math.Floor(_offset.Y / ItemHeight);
        int lastRow = (int)Math.Ceiling((_offset.Y + _viewport.Height) / ItemHeight);
        int first = Math.Min(count - 1, firstRow * _perRow);
        int last = Math.Min(count - 1, (lastRow + 1) * _perRow - 1);
        RemoveOutside(first, last);
        Realize(first, last);
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            int index = generator.IndexFromGeneratorPosition(new GeneratorPosition(i, 0));
            if (index < 0) continue;
            int row = index / _perRow;
            int column = index % _perRow;
            InternalChildren[i].Arrange(new Rect(column * ItemWidth, row * ItemHeight - _offset.Y, ItemWidth, ItemHeight));
        }
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        if (args.Action == NotifyCollectionChangedAction.Reset)
        {
            ItemContainerGenerator.RemoveAll();
            RemoveInternalChildRange(0, InternalChildren.Count);
        }
        InvalidateMeasure();
    }

    private void Realize(int first, int last)
    {
        var generator = ItemContainerGenerator;
        var start = generator.GeneratorPositionFromIndex(first);
        int childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
        using var _ = generator.StartAt(start, GeneratorDirection.Forward, true);
        for (int index = first; index <= last; index++, childIndex++)
        {
            var child = (UIElement)generator.GenerateNext(out bool isNewlyRealized);
            if (isNewlyRealized)
            {
                if (childIndex >= InternalChildren.Count) AddInternalChild(child);
                else InsertInternalChild(childIndex, child);
                generator.PrepareItemContainer(child);
            }
            child.Measure(new Size(ItemWidth, ItemHeight));
        }
    }

    private void RemoveOutside(int first, int last)
    {
        var generator = ItemContainerGenerator;
        for (int i = InternalChildren.Count - 1; i >= 0; i--)
        {
            var position = new GeneratorPosition(i, 0);
            int index = generator.IndexFromGeneratorPosition(position);
            if (index >= first && index <= last) continue;
            generator.Remove(position, 1);
            RemoveInternalChildRange(i, 1);
        }
    }
}
