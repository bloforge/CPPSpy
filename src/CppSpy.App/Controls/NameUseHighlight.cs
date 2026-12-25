using System.Windows.Media;
using CppSpy.App.Services;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace CppSpy.App.Controls;

public sealed class NameUseHighlight : IBackgroundRenderer
{
    private const double Fill = 0.45;
    private readonly TextView _view;
    private IReadOnlyList<(int Start, int Length)> _uses = Array.Empty<(int, int)>();

    public NameUseHighlight(TextView view) => _view = view;

    public KnownLayer Layer => KnownLayer.Selection;

    public IReadOnlyList<(int Start, int Length)> Uses => _uses;

    public void Show(IReadOnlyList<(int Start, int Length)> uses)
    {
        if (_uses.Count == 0 && uses.Count == 0) return;
        _uses = uses;
        _view.InvalidateLayer(Layer);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_uses.Count == 0 || textView.Document is not { } document || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        if (textView.TryFindResource(ThemePalette.SelectionKey) is not Brush brush) return;
        int first = textView.VisualLines[0].FirstDocumentLine.Offset, last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        drawingContext.PushOpacity(Fill);
        foreach (var (start, length) in _uses)
        {
            if (start + length < first || start > last || start + length > document.TextLength) continue;
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = start, Length = length }))
                drawingContext.DrawRectangle(brush, null, rect);
        }
        drawingContext.Pop();
    }
}
