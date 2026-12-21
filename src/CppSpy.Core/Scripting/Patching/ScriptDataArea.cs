using CppSpy.Core.Scripting.Emit;

namespace CppSpy.Core.Scripting.Patching;

internal sealed class ScriptDataArea : IScriptDataArea
{
    private readonly ulong _baseAddress;
    private readonly int _capacity;
    private readonly MemoryStream _bytes = new();
    private readonly Dictionary<string, ulong> _shared = new(StringComparer.Ordinal);

    public ScriptDataArea(ulong baseAddress, int capacity)
    {
        _baseAddress = baseAddress;
        _capacity = capacity;
    }

    public bool Overflow { get; private set; }

    public ulong Add(byte[] bytes, int alignment)
    {
        long offset = (_bytes.Length + alignment - 1) / alignment * alignment;
        bool shareable = bytes.Any(value => value != 0);
        string? key = shareable ? alignment + ":" + Convert.ToBase64String(bytes) : null;
        if (key is not null && _shared.TryGetValue(key, out ulong existing)) return existing;
        ulong address = _baseAddress + (ulong)offset;
        if (offset + bytes.Length > _capacity)
        {
            Overflow = true;
            return address;
        }
        _bytes.SetLength(offset);
        _bytes.Position = offset;
        _bytes.Write(bytes);
        if (key is not null) _shared[key] = address;
        return address;
    }

    public byte[] ToArray() => _bytes.ToArray();
}
