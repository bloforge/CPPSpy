using System.Buffers.Binary;

namespace CppSpy.Core.Scripting.Metadata;

public static class MethodPointerTable
{
    public static Result<ulong[]> Extend(IReadOnlyList<ulong> existing, IReadOnlyDictionary<int, ulong> added)
    {
        int count = existing.Count;
        foreach (var (rid, address) in added)
        {
            if (rid < 1) return Result<ulong[]>.Fail($"method row {rid} is not a method");
            if (address == 0) return Result<ulong[]>.Fail($"method row {rid} has no code");
            count = Math.Max(count, rid);
        }

        var pointers = new ulong[count];
        for (int i = 0; i < existing.Count; i++) pointers[i] = existing[i];
        foreach (var (rid, address) in added)
        {
            if (rid <= existing.Count && existing[rid - 1] != 0) return Result<ulong[]>.Fail($"method row {rid} already has code");
            pointers[rid - 1] = address;
        }
        return Result<ulong[]>.Ok(pointers);
    }

    public static byte[] Serialize(IReadOnlyList<ulong> pointers)
    {
        var bytes = new byte[pointers.Count * 8];
        for (int i = 0; i < pointers.Count; i++) BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(i * 8), pointers[i]);
        return bytes;
    }

    public static IReadOnlyList<ulong> RelocationSlots(ulong tableAddress, IReadOnlyList<ulong> pointers)
    {
        var slots = new List<ulong>();
        for (int i = 0; i < pointers.Count; i++)
            if (pointers[i] != 0) slots.Add(tableAddress + (ulong)i * 8);
        return slots;
    }
}
