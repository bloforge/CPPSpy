using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Data;
using System.Windows.Threading;
using CppSpy.App.Dialogs;
using CppSpy.App.Services;
using CppSpy.Core;
using CppSpy.Core.Cli;

namespace CppSpy.App;

public partial class App : Application
{
    private readonly HashSet<string> _seenCrashes = new(StringComparer.Ordinal);
    private bool _showingCrash;

    protected override void OnStartup(StartupEventArgs e)
    {
        var parsed = CommandLine.Parse(e.Args);
        if (parsed.IsOk && parsed.Value!.Mode == CliMode.Gui)
        {
            DispatcherUnhandledException += OnDispatcherException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainException;
            base.OnStartup(e);
            return;
        }
        Environment.Exit(RunCommandLine(parsed));
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        string key = $"{e.Exception.GetType().FullName}:{e.Exception.Message}";
        if (!_seenCrashes.Add(key)) return;
        string details = CrashLog.Write("ui thread", e.Exception);
        if (_showingCrash) return;
        _showingCrash = true;
        try
        {
            CrashDialog.ShowFor(MainWindow, details);
        }
        finally
        {
            _showingCrash = false;
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        CrashLog.Write("background task", e.Exception);
        e.SetObserved();
        string message = e.Exception.GetBaseException().Message;
        Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.ReportBackgroundFailure(message));
    }

    private static void OnDomainException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception) CrashLog.Write("unhandled", exception);
    }

    private static int RunCommandLine(Result<CliRequest> parsed)
    {
        AttachConsole(-1);
        using var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        using var stderr = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
        if (!parsed.IsOk)
        {
            stderr.WriteLine(parsed.Error);
            stderr.WriteLine(CommandLine.HelpText);
            return 2;
        }
        var request = parsed.Value!;
        switch (request.Mode)
        {
            case CliMode.Help:
                stdout.WriteLine(CommandLine.HelpText);
                return 0;
            case CliMode.Version:
                stdout.WriteLine(typeof(App).Assembly.GetName().Version?.ToString(3) ?? "unknown");
                return 0;
            default:
                return Task.Run(() => DumpRunner.RunAsync(request.Dump!, stdout, stderr)).GetAwaiter().GetResult();
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}

public sealed class BoolToHiddenConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Visible : Visibility.Hidden;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
