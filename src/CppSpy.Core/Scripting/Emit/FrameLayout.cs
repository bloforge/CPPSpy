namespace CppSpy.Core.Scripting.Emit;

internal sealed class FrameLayout(int outgoingBytes)
{
    private readonly Dictionary<int, int> _variables = [];
    private readonly Stack<int> _free = new();
    private int _count;

    public int OutgoingBytes => outgoingBytes;

    public int SlotCount => _count;

    public int Variable(int id)
    {
        if (_variables.TryGetValue(id, out int slot)) return slot;
        slot = _count++;
        _variables[id] = slot;
        return slot;
    }

    public int Block(int id, int bytes)
    {
        if (_variables.TryGetValue(id, out int slot)) return slot;
        slot = Reserve(bytes);
        _variables[id] = slot;
        return slot;
    }

    public int Reserve(int bytes)
    {
        int slot = _count;
        _count += (bytes + 7) / 8;
        return slot;
    }

    public int Temp() => _free.Count > 0 ? _free.Pop() : _count++;

    public void Release(int slot) => _free.Push(slot);

    public int Offset(int slot) => outgoingBytes + slot * 8;

    public int Size => (outgoingBytes + _count * 8 + 16 + 15) / 16 * 16;
}
