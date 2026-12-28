using System.Text;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Il2Cpp;

internal static class PinvokeImports
{
    private const int MaxWords = 128;

    public static (string Module, string EntryPoint)? Find(Il2CppProgram program, MethodInfo method)
    {
        if ((method.Def.Flags & 0x2000) == 0 || method.Address == 0 || !program.Image.IsArm64) return null;
        if (program.Image.ReadAt(method.Address, MaxWords * 4) is not { } code) return null;
        var bytes = code.Span;
        var words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++) words[i] = BitConverter.ToUInt32(bytes.Slice(i * 4, 4));
        return Find(words, method.Address, address => ReadCString(program.Image, address));
    }

    internal static (string Module, string EntryPoint)? Find(IReadOnlyList<uint> words, ulong address, Func<ulong, string?> readString)
    {
        var registers = new ulong?[32];
        var stores = new Dictionary<(int Base, long Offset), ulong>();
        for (int i = 0; i < words.Count; i++)
        {
            uint word = words[i];
            ulong pc = address + (ulong)(i * 4);
            if (A64.IsBl(word) || A64.IsBlr(word) || A64.IsRet(word) || A64.IsBr(word)) break;
            if (A64.IsAdrp(word)) registers[A64.Rd(word)] = A64.AdrpTarget(pc, word);
            else if (A64.IsAddImm64(word)) registers[A64.Rd(word)] = A64.Rn(word) != 31 && registers[A64.Rn(word)] is { } baseValue ? baseValue + A64.AddImmValue(word) : null;
            else if ((word & 0x7F800000) == 0x52800000) registers[A64.Rd(word)] = (ulong)((word >> 5) & 0xFFFF) << (int)(((word >> 21) & 3) * 16);
            else if ((word & 0xFFE0FFE0) == 0xAA0003E0) registers[A64.Rd(word)] = Value(registers, (int)((word >> 16) & 0x1F));
            else if ((word & 0xFFC00000) == 0xF9000000) Store(stores, registers, A64.Rn(word), ((word >> 10) & 0xFFF) * 8, A64.Rd(word));
            else if ((word & 0xFFE00C00) == 0xF8000000) Store(stores, registers, A64.Rn(word), SignExtend((word >> 12) & 0x1FF, 9), A64.Rd(word));
            else if ((word & 0xFFC00000) == 0xA9000000)
            {
                long offset = SignExtend((word >> 15) & 0x7F, 7) * 8;
                Store(stores, registers, A64.Rn(word), offset, A64.Rd(word));
                Store(stores, registers, A64.Rn(word), offset + 8, (int)((word >> 10) & 0x1F));
            }
            else
            {
                registers[A64.Rd(word)] = null;
                registers[(word >> 10) & 0x1F] = null;
            }
        }
        foreach (var ((baseRegister, offset), modulePointer) in stores.OrderBy(s => s.Key.Base).ThenBy(s => s.Key.Offset))
        {
            if (readString(modulePointer) is not { Length: > 0 } module || !Has(stores, baseRegister, offset + 8, module.Length)) continue;
            if (!stores.TryGetValue((baseRegister, offset + 16), out ulong entryPointer) || readString(entryPointer) is not { Length: > 0 } entry || !Has(stores, baseRegister, offset + 24, entry.Length)) continue;
            return (module, entry);
        }
        return null;
    }

    private static ulong? Value(ulong?[] registers, int register) => register == 31 ? 0 : registers[register];

    private static void Store(Dictionary<(int Base, long Offset), ulong> stores, ulong?[] registers, int baseRegister, long offset, int source)
    {
        if (baseRegister is not (31 or 29)) return;
        if (Value(registers, source) is { } value) stores[(baseRegister, offset)] = value;
        else stores.Remove((baseRegister, offset));
    }

    private static bool Has(Dictionary<(int Base, long Offset), ulong> stores, int baseRegister, long offset, int value) =>
        stores.TryGetValue((baseRegister, offset), out ulong stored) && stored == (ulong)value;

    private static long SignExtend(uint value, int bits) => (long)((ulong)value << (64 - bits)) >> (64 - bits);

    private static string? ReadCString(BinaryImage image, ulong address)
    {
        if (image.ReadAt(address, 256) is not { } memory) return null;
        var span = memory.Span;
        int end = span.IndexOf((byte)0);
        if (end <= 0) return null;
        foreach (byte value in span[..end])
            if (value is < 0x20 or > 0x7E) return null;
        return Encoding.ASCII.GetString(span[..end]);
    }
}
