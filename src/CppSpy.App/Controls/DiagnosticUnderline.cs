using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace CppSpy.App.Controls;

public sealed class DiagnosticUnderline : IBackgroundRenderer
{
    private const double Step = 3, Rise = 2.5;
    private readonly TextView _view;
    private readonly TextSegmentCollection<DiagnosticMark> _marks;

    public DiagnosticUnderline(TextView view, TextDocument document)
    {
        _view = view;
        _marks = new TextSegmentCollection<DiagnosticMark>(document);
    }

    public KnownLayer Layer => KnownLayer.Selection;

    public void Show(IEnumerable<DiagnosticMark> marks)
    {
        _marks.Clear();
        foreach (var mark in marks) _marks.Add(mark);
        _view.InvalidateLayer(Layer);
    }

    public string? MessageAt(int offset)
    {
        var messages = _marks.FindSegmentsContaining(offset).Select(mark => mark.Message).Distinct().ToList();
        return messages.Count == 0 ? null : string.Join("\n", messages);
    }

    public DiagnosticMark? Next(int offset) => _marks.FirstOrDefault(mark => mark.StartOffset > offset) ?? _marks.FirstOrDefault();

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_marks.Count == 0 || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        int start = textView.VisualLines[0].FirstDocumentLine.Offset, end = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        foreach (var mark in _marks.FindOverlappingSegments(start, end - start))
        {
            if (textView.TryFindResource(mark.IsError ? "CodeReturnBrush" : "CodePatchedBrush") is not Brush brush) continue;
            var pen = new Pen(brush, 1.2);
            pen.Freeze();
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, mark)) drawingContext.DrawGeometry(null, pen, Wave(rect));
        }
    }

    private static StreamGeometry Wave(Rect rect)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            double right = Math.Max(rect.Right, rect.Left + Step * 2), bottom = rect.Bottom - 0.5;
            context.BeginFigure(new Point(rect.Left, bottom), false, false);
            bool up = true;
            for (double x = rect.Left + Step; x <= right; x += Step, up = !up) context.LineTo(new Point(x, up ? bottom - Rise : bottom), true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
