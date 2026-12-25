using System.Windows.Media;
using CppSpy.App.Services;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace CppSpy.App.Controls;

public sealed class BracketHighlight : IBackgroundRenderer
{
    private readonly TextView _view;
    private (int Open, int Close)? _pair;

    public BracketHighlight(TextView view) => _view = view;

    public KnownLayer Layer => KnownLayer.Selection;

    public void Show((int Open, int Close)? pair)
    {
        if (_pair == pair) return;
        _pair = pair;
        _view.InvalidateLayer(Layer);
    }

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (_pair is not { } pair || textView.Document is not { } document || pair.Close >= document.TextLength) return;
        if (textView.TryFindResource(ThemePalette.AccentKey) is not Brush brush) return;
        var pen = new Pen(brush, 1);
        pen.Freeze();
        foreach (int offset in new[] { pair.Open, pair.Close })
        {
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = offset, Length = 1 }))
                drawingContext.DrawRectangle(null, pen, rect);
        }
    }
}
