using System.Windows;

namespace CppSpy.App.Dialogs;

public partial class ExportProgressDialog : Window
{
    public ExportProgressDialog()
    {
        InitializeComponent();
    }

    public CancellationTokenSource Cancellation { get; } = new();

    public void SetStatus(string text)
    {
        if (!Cancellation.IsCancellationRequested) Status.Text = text;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        Cancellation.Cancel();
        CancelButton.IsEnabled = false;
        Status.Text = "cancelling...";
    }
}
