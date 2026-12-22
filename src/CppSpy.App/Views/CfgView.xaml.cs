using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using CppSpy.App.Services;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.App.Views;

public partial class CfgView : UserControl
{
    private const double CodeFontSize = 12, LineHeight = 16, PadX = 10, PadY = 6, Lane = 14;
    private static readonly Typeface Mono = new("Cascadia Mono, Consolas, Courier New");

    private static readonly Brush Taken = new SolidColorBrush(Color.FromRgb(0x3C, 0xA8, 0x4A));
    private static readonly Brush NotTaken = new SolidColorBrush(Color.FromRgb(0xE0, 0x55, 0x4F));
    private static readonly Brush Plain = new SolidColorBrush(Color.FromRgb(0x3B, 0x8F, 0xE8));
    private static readonly Brush Switch = new SolidColorBrush(Color.FromRgb(0xA8, 0x6B, 0xD6));

    private readonly Workspace _ws;
    private double _zoom = 1;

    public CfgView(Workspace workspace, Function function)
    {
        InitializeComponent();
        _ws = workspace;
        Function = function;
        Rebuild();
    }

    public Function Function { get; }

    public event Action<ulong>? Navigate;

    public void Rebuild()
    {
        Graph.Children.Clear();
        var prepared = Analyzer.Prepare(_ws.Image, Function);
        if (!prepared.IsOk) { Info.Text = prepared.Error; return; }
        BasicBlockBuilder.Build(Function);
        var blocks = Function.BasicBlocks;

        double charWidth = new FormattedText("M", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Mono, CodeFontSize, Brushes.Black,
            VisualTreeHelper.GetDpi(this).PixelsPerDip).WidthIncludingTrailingWhitespace;

        string Line(Instruction i)
        {
            string note = _ws.Image.Comments.GetValueOrDefault(i.Addr) is { Length: > 0 } comment ? "  ; " + comment : "";
            return $"{i.Addr:X}  {i.Mnemonic,-6} {i.OpStr}{note}";
        }
        var lines = blocks.ToDictionary(b => b.Start, b => b.Instructions.Select(Line).ToList());
        (double, double) Measure(BasicBlock b)
        {
            var blockLines = lines[b.Start];
            return (blockLines.Max(s => s.Length) * charWidth + PadX * 2 + 16, blockLines.Count * LineHeight + PadY * 2 + 4);
        }

        var layout = GraphLayout.Compute(blocks, Measure);
        var nodesById = layout.Nodes.ToDictionary(n => n.Id);
        double outsideX = layout.Width + 30;

        foreach (var edge in layout.Edges)
        {
            if (!nodesById.TryGetValue(edge.From, out var source) || !nodesById.TryGetValue(edge.To, out var target)) continue;
            AddEdge(edge, source, target, outsideX);
        }

        foreach (var node in layout.Nodes)
        {
            var text = new TextBlock
            {
                Text = string.Join("\n", lines[node.Id]),
                FontFamily = Mono.FontFamily,
                FontSize = CodeFontSize,
                LineHeight = LineHeight,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Margin = new Thickness(PadX, PadY, PadX, PadY),
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, ThemePalette.TextKey);
            var box = new Border
            {
                Width = node.Width,
                Height = node.Height,
                Child = text,
                BorderThickness = new Thickness(1.2),
                CornerRadius = new CornerRadius(1.5),
                Cursor = Cursors.Hand,
            };
            box.SetResourceReference(Border.BackgroundProperty, ThemePalette.SurfaceKey);
            box.SetResourceReference(Border.BorderBrushProperty, ThemePalette.ControlBorderKey);
            box.MouseLeftButtonDown += (_, _) => Navigate?.Invoke(node.Id);
            Canvas.SetLeft(box, node.X);
            Canvas.SetTop(box, node.Y);
            Panel.SetZIndex(box, 1);
            Graph.Children.Add(box);
        }

        int lanes = layout.Edges.Count(edge => edge.Lane >= 0);
        Graph.Width = layout.Width + 60 + Lane * Math.Max(lanes, 1);
        Graph.Height = layout.Height + 20;
        Info.Text = $"{Function.DisplayName}: {blocks.Count} blocks, {layout.Edges.Count} edges";
        Dispatcher.BeginInvoke(FitIfLarge, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void AddEdge(LayoutEdge edge, LayoutNode source, LayoutNode target, double outsideX)
    {
        var brush = edge.Kind switch
        {
            EdgeKind.ConditionalTrue => Taken,
            EdgeKind.ConditionalFalse => NotTaken,
            EdgeKind.Indirect => Switch,
            _ => Plain,
        };

        var start = new Point(source.X + source.Width / 2, source.Y + source.Height);
        var end = new Point(target.X + target.Width / 2, target.Y);
        var figure = new PathFigure { StartPoint = start };
        if (edge.Lane < 0)
        {
            double handle = Math.Max(24, (end.Y - start.Y) / 2);
            figure.Segments.Add(new BezierSegment(new Point(start.X, start.Y + handle), new Point(end.X, end.Y - handle), end, true));
        }
        else
        {
            double laneX = outsideX + edge.Lane * Lane;
            figure.Segments.Add(new BezierSegment(new Point(start.X, start.Y + 20), new Point(laneX, start.Y + 20), new Point(laneX, (start.Y + end.Y) / 2), true));
            figure.Segments.Add(new BezierSegment(new Point(laneX, end.Y - 20), new Point(end.X, end.Y - 20), end, true));
        }
        Graph.Children.Add(new Path
        {
            Data = new PathGeometry(new[] { figure }),
            Stroke = brush,
            StrokeThickness = 1.6,
            StrokeDashArray = edge.IsBack || edge.Kind == EdgeKind.Indirect ? new DoubleCollection { 4, 3 } : null,
        });
        Graph.Children.Add(new Polygon
        {
            Points = new PointCollection { end, new Point(end.X - 5, end.Y - 9), new Point(end.X + 5, end.Y - 9) },
            Fill = brush,
        });
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.02, 3);
        Scale.ScaleX = Scale.ScaleY = _zoom;
        ZoomText.Text = $"{_zoom:P0}";
    }

    private void FitIfLarge()
    {
        Host.UpdateLayout();
        double width = Graph.Width + 48, height = Graph.Height + 48;
        double fit = Math.Min(Scroll.ViewportWidth / width, Scroll.ViewportHeight / height);
        SetZoom(fit > 0 && fit < 1 ? fit : 1);
    }

    private void OnFit(object sender, RoutedEventArgs e) => FitIfLarge();
    private void OnZoomIn(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.25);
    private void OnZoomOut(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.25);

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        SetZoom(e.Delta > 0 ? _zoom * 1.1 : _zoom / 1.1);
        e.Handled = true;
    }
}
