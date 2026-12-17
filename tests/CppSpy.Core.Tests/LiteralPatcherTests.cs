using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class LiteralPatcherTests
{
    private static byte[] Build(int version, params string[] literals)
    {
        bool wide = version >= 35;
        var data = Encoding.UTF8.GetBytes(string.Concat(literals));
        int entrySize = wide ? 4 : 8;
        int dataHeader = version >= 38 ? 20 : 16;
        int tableOffset = dataHeader + (version >= 38 ? 12 : 8);
        int tableSize = entrySize * (literals.Length + (wide ? 1 : 0));
        int dataOffset = tableOffset + tableSize;
        var file = new byte[dataOffset + data.Length + 16];
        BinaryPrimitives.WriteUInt32LittleEndian(file, 0xFAB11BAF);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), version);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8), tableOffset);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(12), tableSize);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(dataHeader), dataOffset);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(dataHeader + 4), data.Length);
        int cursor = 0;
        for (int i = 0; i < literals.Length; i++)
        {
            int length = Encoding.UTF8.GetByteCount(literals[i]);
            int entry = tableOffset + i * entrySize;
            if (wide) BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(entry), cursor);
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(entry), (uint)length);
                BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(entry + 4), cursor);
            }
            cursor += length;
        }
        if (wide) BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(tableOffset + literals.Length * 4), cursor);
        data.CopyTo(file, dataOffset);
        return file;
    }

    private static string[] Read(byte[] file)
    {
        int version = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(4));
        int tableOffset = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(8));
        int tableSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(12));
        int dataHeader = version >= 38 ? 20 : 16;
        int dataOffset = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(dataHeader));
        int dataSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(dataHeader + 4));
        if (version >= 35)
        {
            var starts = Enumerable.Range(0, tableSize / 4).Select(i => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(tableOffset + i * 4))).ToArray();
            Assert.Equal(dataSize, starts[^1]);
            return Enumerable.Range(0, starts.Length - 1).Select(i => Encoding.UTF8.GetString(file, dataOffset + starts[i], starts[i + 1] - starts[i])).ToArray();
        }
        return Enumerable.Range(0, tableSize / 8).Select(i =>
        {
            int entry = tableOffset + i * 8;
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(entry));
            int start = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(entry + 4));
            return Encoding.UTF8.GetString(file, dataOffset + start, length);
        }).ToArray();
    }

    private static Dictionary<int, string> Edits(params (int Index, string Text)[] edits) => edits.ToDictionary(e => e.Index, e => e.Text);

    [Theory]
    [InlineData(31)]
    [InlineData(35)]
    [InlineData(108)]
    public void ChangedLiteralsReadBackAndTheOthersDoNot(int version)
    {
        var original = new[] { "alpha", "be", "gamma gamma", "d", "" };
        var file = Build(version, original);

        var patched = LiteralPatcher.Apply(file, Edits((0, "a much longer replacement"), (1, "x"), (2, ""), (3, "🎮 héllo"), (4, "last")));

        Assert.True(patched.IsOk, patched.Error);
        Assert.Equal(new[] { "a much longer replacement", "x", "", "🎮 héllo", "last" }, Read(patched.Value!));
    }

    [Theory]
    [InlineData(31)]
    [InlineData(35)]
    public void OnlyTheLastLiteralCanBeChangedAndTheOthersStayTheSame(int version)
    {
        var original = new[] { "one", "two", "three" };
        var file = Build(version, original);

        var patched = LiteralPatcher.Apply(file, Edits((2, new string('z', 3000))));

        Assert.True(patched.IsOk, patched.Error);
        Assert.Equal(new[] { "one", "two", new string('z', 3000) }, Read(patched.Value!));
    }

    [Fact]
    public void NoEditsLeaveTheFileAsItWas()
    {
        var file = Build(35, "one", "two");

        var patched = LiteralPatcher.Apply(file, Edits());

        Assert.True(patched.IsOk, patched.Error);
        Assert.Equal(file, patched.Value!);
    }

    [Theory]
    [InlineData(35, 2)]
    [InlineData(35, 3)]
    [InlineData(31, 3)]
    [InlineData(35, -1)]
    public void AnUnknownLiteralIsRefused(int version, int index)
    {
        var file = Build(version, "one", "two");

        Assert.False(LiteralPatcher.Apply(file, Edits((index, "x"))).IsOk);
    }
}
