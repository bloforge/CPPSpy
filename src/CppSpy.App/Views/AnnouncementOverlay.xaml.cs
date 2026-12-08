using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;
using CppSpy.App.Services;
using Markdig;

namespace CppSpy.App.Views;

public partial class AnnouncementOverlay : UserControl
{
    private static readonly MarkdownPipeline Pipeline = Markdig.Wpf.MarkdownExtensions.UseSupportedExtensions(new MarkdownPipelineBuilder()).Build();
    private static Brush TextBrush => (Brush)Application.Current.FindResource(ThemePalette.TextKey);
    private static Brush LinkBrush => (Brush)Application.Current.FindResource(ThemePalette.AccentKey);

    public AnnouncementOverlay()
    {
        InitializeComponent();
        Loaded += (_, _) => Glass.Track(Card);
        Unloaded += (_, _) => Glass.Untrack(Card);
    }

    public event Action? Closed;

    public void Show(string markdown)
    {
        var document = Markdig.Wpf.Markdown.ToFlowDocument(markdown.Replace("![", "["), Pipeline);
        Paint(document, false);
        document.AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(OpenLink));
        Body.Document = document;
        Visibility = Visibility.Visible;
    }

    public void Hide() => Visibility = Visibility.Collapsed;

    private static void Paint(DependencyObject element, bool inLink)
    {
        bool link = inLink || element is Hyperlink;
        if (element is TextElement text) text.SetValue(TextElement.ForegroundProperty, link ? LinkBrush : TextBrush);
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>()) Paint(child, link);
    }

    private static void OpenLink(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        if (e.Uri is { IsAbsoluteUri: true, Scheme: "https" } uri)
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private void OnClose(object sender, RoutedEventArgs e) => Closed?.Invoke();
}
