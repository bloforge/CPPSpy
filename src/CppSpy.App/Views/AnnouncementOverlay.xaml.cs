using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Navigation;
using Markdig;

namespace CppSpy.App.Views;

public partial class AnnouncementOverlay : UserControl
{
    private static readonly MarkdownPipeline Pipeline = Markdig.Wpf.MarkdownExtensions.UseSupportedExtensions(new MarkdownPipelineBuilder()).Build();

    public AnnouncementOverlay()
    {
        InitializeComponent();
    }

    public event Action? Closed;

    public void Show(string markdown)
    {
        var document = Markdig.Wpf.Markdown.ToFlowDocument(markdown.Replace("![", "["), Pipeline);
        document.AddHandler(Hyperlink.RequestNavigateEvent, new RequestNavigateEventHandler(OpenLink));
        Body.Document = document;
        Visibility = Visibility.Visible;
    }

    public void Hide() => Visibility = Visibility.Collapsed;

    private static void OpenLink(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        if (e.Uri is { IsAbsoluteUri: true, Scheme: "https" } uri)
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    private void OnClose(object sender, RoutedEventArgs e) => Closed?.Invoke();
}
