using System.Collections.ObjectModel;
using System.ComponentModel;

namespace CppSpy.App.ViewModels;

public sealed class NavNode : INotifyPropertyChanged
{
    private string _header;

    public NavNode(string header, object? tag = null, string? detail = null)
    {
        _header = header;
        Tag = tag;
        Detail = detail;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Header
    {
        get => _header;
        set
        {
            if (_header == value) return;
            _header = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Header)));
        }
    }

    public string? Detail { get; }
    public object? Tag { get; }
    public bool IsGroup => Tag is null;
    public bool IsExpanded { get; set; }
    public ObservableCollection<NavNode> Children { get; } = new();
}
