namespace CppSpy.Core.Scripting.Emit;

internal sealed class CodeBuffer
{
    private readonly List<uint> _words = [];
    private readonly List<Fixup> _fixups = [];
    private readonly List<int> _labels = [];
    private readonly List<PendingBranch> _branches = [];

    private sealed record PendingBranch(int Word, string Prefix, int Label);

    public int Position => _words.Count;

    public IReadOnlyList<Fixup> Fixups => _fixups;

    public int NewLabel()
    {
        _labels.Add(-1);
        return _labels.Count - 1;
    }

    public void Bind(int label) => _labels[label] = Position;

    public void Emit(string text) => _words.Add(Asm.Word(text, Position));

    public void EmitFixed(string text, FixupKind kind, ulong value)
    {
        _fixups.Add(new Fixup(Position, kind, unchecked((long)value)));
        Emit(text);
    }

    public void Branch(string prefix, int label)
    {
        _branches.Add(new PendingBranch(Position, prefix, label));
        Emit(prefix + Asm.Hex(Position * 4L));
    }

    public void Call(FixupKind kind, ulong address) => EmitFixed("bl " + Asm.Hex(Position * 4L), kind, address);

    public void Adr(string register, int label) => Branch($"adr {register}, ", label);

    public void Data(byte[] bytes)
    {
        for (int i = 0; i < bytes.Length; i += 4)
        {
            var word = new byte[4];
            Array.Copy(bytes, i, word, 0, Math.Min(4, bytes.Length - i));
            _words.Add(BitConverter.ToUInt32(word, 0));
        }
    }

    public void PageAddress(string register, ulong address) =>
        EmitFixed($"adrp {register}, {Asm.Hex(Position * 4L)}", FixupKind.PageAddress, address);

    public void PageOffset(string register, ulong address) =>
        EmitFixed($"add {register}, {register}, #0", FixupKind.PageOffset, address);

    public void PageLoad(string destination, string page, ulong address) =>
        EmitFixed($"ldr {destination}, [{page}, #0]", FixupKind.LoadPageOffset, address);

    public uint[] Finish()
    {
        foreach (var branch in _branches)
        {
            int target = _labels[branch.Label];
            if (target < 0) throw new EmitException("internal error: unbound label");
            _words[branch.Word] = Asm.Word(branch.Prefix + Asm.Hex(target * 4L), branch.Word);
        }
        return _words.ToArray();
    }
}
