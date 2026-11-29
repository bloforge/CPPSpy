namespace CppSpy.App.Services;

public readonly record struct Location(string Kind, long A, long B = 0, long C = 0);

public sealed class NavigationHistory
{
    private const int MaxItems = 200;
    private readonly List<Location> _items = new();
    private int _position = -1;

    public bool CanGoBack => _position > 0;
    public bool CanGoForward => _position >= 0 && _position < _items.Count - 1;

    public void Clear()
    {
        _items.Clear();
        _position = -1;
    }

    public void Visit(Location where)
    {
        if (_position >= 0 && _items[_position] == where) return;
        if (_position < _items.Count - 1) _items.RemoveRange(_position + 1, _items.Count - _position - 1);
        _items.Add(where);
        if (_items.Count > MaxItems) _items.RemoveAt(0);
        _position = _items.Count - 1;
    }

    public Location? Back() => CanGoBack ? _items[--_position] : null;
    public Location? Forward() => CanGoForward ? _items[++_position] : null;
}
