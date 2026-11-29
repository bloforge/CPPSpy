using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CppSpy.Core;

namespace CppSpy.App.Views;

public partial class ConsolePanel : UserControl
{
    private readonly List<string> _history = new();
    private int _historyPos;
    private Workspace? _ws;
    private bool _busy;

    public ConsolePanel() => InitializeComponent();

    public void Attach(Workspace? workspace)
    {
        _ws = workspace;
        Output.Clear();
        Append(workspace is null ? "open a binary to use the console" : "ready. example: Image.Functions.Count");
    }

    public void FocusInput() => Input.Focus();

    public async Task RunAsync(string code)
    {
        if (_ws is null) { Append("no binary is open"); return; }
        if (_busy || string.IsNullOrWhiteSpace(code)) return;

        _busy = true;
        Input.IsEnabled = false;
        Append("> " + (code.Contains('\n') ? "(script)" : code));
        try
        {
            var result = await _ws.ScriptEngine.ExecuteAsync(code);
            if (result.Output.Length > 0) Append(result.Output.TrimEnd());
            if (result.Error is not null) Append("error: " + result.Error);
        }
        finally
        {
            _busy = false;
            Input.IsEnabled = true;
            Input.Focus();
        }
    }

    private void Append(string text)
    {
        Output.AppendText(text + Environment.NewLine);
        Output.ScrollToEnd();
    }

    private async void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when !string.IsNullOrWhiteSpace(Input.Text):
                string code = Input.Text;
                _history.Add(code);
                _historyPos = _history.Count;
                Input.Clear();
                e.Handled = true;
                await RunAsync(code);
                break;
            case Key.Up when _historyPos > 0:
                Input.Text = _history[--_historyPos];
                Input.CaretIndex = Input.Text.Length;
                e.Handled = true;
                break;
            case Key.Down when _historyPos < _history.Count:
                _historyPos++;
                Input.Text = _historyPos < _history.Count ? _history[_historyPos] : "";
                Input.CaretIndex = Input.Text.Length;
                e.Handled = true;
                break;
        }
    }

    private void OnClear(object sender, RoutedEventArgs e) => Output.Clear();
}
