using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Media;
using CppSpy.App.Services;
using CppSpy.Core.Explorer;

namespace CppSpy.App.ViewModels;

public sealed class ExplorerNodeVm : INotifyPropertyChanged
{
    private static readonly ExplorerNodeVm PlaceholderNode = new(null);
    private bool _expanded, _loaded, _selected, _multiSelected;

    public ExplorerNodeVm(ExplorerNode? model)
    {
        Model = model;
        if (model is null) return;
        var badge = NodeStyle.For(model.Kind);
        Letter = badge.Letter;
        BadgeBrush = badge.Fill;
        if (model.HasChildren) Children.Add(PlaceholderNode);
        _expanded = model.Expanded && model.HasChildren;
        if (_expanded) Load();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ExplorerNode? Model { get; }
    public string Title => Model?.Title ?? "…";
    public string? Detail => Model?.Detail;
    public string Letter { get; } = "";
    public Brush BadgeBrush { get; } = Brushes.Transparent;
    public bool HasBadge => Letter.Length > 0;
    public bool IsGroup => Model is { Kind: NodeKind.Group or NodeKind.Page };
    public ObservableCollection<ExplorerNodeVm> Children { get; } = new();

    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            if (value) Load();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public bool IsMultiSelected
    {
        get => _multiSelected;
        set
        {
            if (_multiSelected == value) return;
            _multiSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMultiSelected)));
        }
    }

    private void Load()
    {
        if (_loaded || Model is null) return;
        _loaded = true;
        Children.Clear();
        foreach (var child in Model.LoadChildren()) Children.Add(new ExplorerNodeVm(child));
    }
}
