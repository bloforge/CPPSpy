using System.Windows;
using System.Windows.Media;
using CppSpy.App.Services;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace CppSpy.App.Controls;

public sealed class ChangedLineMargin : AbstractMargin
{
    private const double BarWidth = 3;
    private IReadOnlySet<int> _lines = new HashSet<int>();

    public void Show(IReadOnlySet<int> lines)
    {
        _lines = lines;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(BarWidth + 3, 0);

    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        if (oldTextView is not null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (_lines.Count == 0 || TextView is not { VisualLinesValid: true } view || TryFindResource(ThemePalette.AccentKey) is not Brush brush) return;
        foreach (var line in view.VisualLines)
            if (_lines.Contains(line.FirstDocumentLine.LineNumber))
                drawingContext.DrawRectangle(brush, null, new Rect(1, line.VisualTop - view.VerticalOffset, BarWidth, line.Height));
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();
}
