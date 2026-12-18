using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class ConstantMatcher
{
    public static bool MatchesSingle(uint word, ConstantQuery query)
    {
        if (query.Kind == ConstantKind.Single && A64Move.TryFmovImmediate(word, out ulong bits, out bool isDouble))
            return !isDouble && bits == query.Bits;
        return A64Move.IsMovWide(word) && A64Move.Opc(word) != A64Move.MovK
            && A64Move.TryMovWide(word, 0, out ulong value) && IntegerMatches(word, value, query);
    }

    public static bool MatchesPair(uint first, uint second, ConstantQuery query)
    {
        if (!A64Move.IsMovWide(first) || A64Move.Opc(first) == A64Move.MovK) return false;
        if (!A64Move.IsMovWide(second) || A64Move.Opc(second) != A64Move.MovK) return false;
        if (A64Move.Rd(first) != A64Move.Rd(second) || A64Move.Wide(first) != A64Move.Wide(second)) return false;
        if (!A64Move.TryMovWide(first, 0, out ulong partial)) return false;
        return A64Move.TryMovWide(second, partial, out ulong value) && IntegerMatches(second, value, query);
    }

    public static bool MatchesLiteral(uint word, ReadOnlySpan<byte> pool, ConstantQuery query)
    {
        if (!A64.IsLiteralLoad(word)) return false;
        bool simd = ((word >> 26) & 1) != 0;
        int opc = (int)((word >> 30) & 3);
        if (!simd && query.Kind == ConstantKind.Integer)
        {
            if (opc == 0 && pool.Length >= 4) return IntegerMatches(0, BinaryPrimitives.ReadUInt32LittleEndian(pool), query);
            if (opc == 1 && pool.Length >= 8) return IntegerMatches(1u << 31, BinaryPrimitives.ReadUInt64LittleEndian(pool), query);
            return false;
        }
        return simd && query.Kind == ConstantKind.Single && opc == 0 && pool.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(pool) == query.Bits;
    }

    private static bool IntegerMatches(uint word, ulong value, ConstantQuery query)
    {
        if (query.Kind == ConstantKind.Single) return !A64Move.Wide(word) && (uint)value == (uint)query.Bits;
        if (!A64Move.Wide(word)) return (uint)value == (uint)query.Bits;
        if (value == query.Bits) return true;
        return query.Narrow && value == (ulong)(long)(int)(uint)query.Bits;
    }
}
