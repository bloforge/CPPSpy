using System.Windows;
using CppSpy.App.Views;
using CppSpy.Core.Analysis;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ShowComplexityReportAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        using var cancel = new CancellationTokenSource();
        _irDumpCancel = cancel;
        CancelBusy.Visibility = Visibility.Visible;
        SetBusy(true, "measuring function complexity...");
        try
        {
            var rows = await Task.Run(() => ComplexityReport.Build(workspace.Image, cancel.Token), cancel.Token);
            if (workspace != _ws) return;
            SetBusy(false, $"measured {rows.Count:N0} function(s)");
            if (_tabs.TryGetValue("complexity", out var stale)) CloseTab(stale);
            OpenDoc("complexity", () =>
            {
                var view = new ComplexityReportView(rows);
                view.Navigate += address => NavigateTo(address);
                return (view, "Complexity Report");
            }, preview: false);
        }
        catch (OperationCanceledException)
        {
            SetBusy(false, "complexity report cancelled");
        }
        catch (AggregateException exception)
        {
            SetBusy(false, "failed to measure complexity: " + (exception.InnerException ?? exception).Message);
        }
        finally
        {
            _irDumpCancel = null;
            CancelBusy.Visibility = Visibility.Collapsed;
        }
    }
}
