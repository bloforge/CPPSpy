using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

internal sealed record MetadataFixture(byte[] Data, int[] Offsets, int[] Sizes, int DefaultPad)
{
    private const int TableCount = 31;
    private const int HeaderSize = 8 + TableCount * 8;
    private const int Types = 40, Methods = 80, Fields = 80, Parameters = 80, Properties = 12, Events = 6, LiteralCount = 40;

    public static MetadataFixture Build(int version = 31, (int Mul, int Add)? cipher = null)
    {
        MetadataFixture fixture = Layout(version, 0);
        for (int extra = 1; extra < 8 && fixture.DefaultPad != 4; extra++) fixture = Layout(version, extra);
        if (cipher is not { } key) return fixture;
        var data = (byte[])fixture.Data.Clone();
        Encrypt(data, fixture.Offsets[1], fixture.Sizes[1], key);
        Encrypt(data, fixture.Offsets[2], fixture.Sizes[2], key);
        return fixture with { Data = data };
    }

    private static void Encrypt(byte[] data, int start, int length, (int Mul, int Add) key)
    {
        for (int i = start; i < start + length; i++) data[i] ^= (byte)((key.Mul * i + key.Add) & 0xFF);
    }

    private static MetadataFixture Layout(int version, int heapExtra)
    {
        bool v31 = version == 31;
        var heap = new MemoryStream();
        int Str(string text)
        {
            int at = (int)heap.Position;
            heap.Write(Encoding.UTF8.GetBytes(text));
            heap.WriteByte(0);
            return at;
        }
        int ns = Str("Fixture.Namespace");
        var typeNames = Enumerable.Range(0, Types).Select(i => Str($"Type{i}")).ToArray();
        var methodNames = Enumerable.Range(0, Methods).Select(i => Str($"Method{i}")).ToArray();
        var fieldNames = Enumerable.Range(0, Fields).Select(i => Str($"field{i}")).ToArray();
        var paramNames = Enumerable.Range(0, Parameters).Select(i => Str($"param{i}")).ToArray();
        var propertyNames = Enumerable.Range(0, Properties).Select(i => Str($"Prop{i}")).ToArray();
        var eventNames = Enumerable.Range(0, Events).Select(i => Str($"Event{i}")).ToArray();
        var imageNames = Enumerable.Range(0, Types).Select(i => Str($"Image{i}.dll")).ToArray();
        var assemblyNames = Enumerable.Range(0, Types).Select(i => Str($"Assembly{i}")).ToArray();
        int genericName = Str("T");
        heap.Write(new byte[heapExtra]);
        byte[] heapBytes = heap.ToArray();

        var literals = Enumerable.Range(0, LiteralCount).Select(i => $"literal {i} of the metadata fixture").ToArray();
        int literalTotal = literals.Sum(text => Encoding.UTF8.GetByteCount(text));
        literals[^1] += new string('x', (6 - literalTotal % 8 + 8) % 8);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        var offsets = new int[TableCount];
        var sizes = new int[TableCount];
        void Begin(int table) => offsets[table] = (int)stream.Position;
        void End(int table) => sizes[table] = (int)stream.Position - offsets[table];
        void Pad8()
        {
            while (stream.Position % 8 != 0) writer.Write((byte)0);
        }

        writer.Write(new byte[HeaderSize]);

        Begin(0);
        int literalIndex = 0;
        foreach (var text in literals)
        {
            writer.Write((uint)Encoding.UTF8.GetByteCount(text));
            writer.Write(literalIndex);
            literalIndex += Encoding.UTF8.GetByteCount(text);
        }
        End(0);

        Begin(1);
        foreach (var text in literals) writer.Write(Encoding.UTF8.GetBytes(text));
        Pad8();
        End(1);

        Begin(2);
        writer.Write(heapBytes);
        End(2);

        Begin(3);
        for (int i = 0; i < Events; i++)
        {
            writer.Write(eventNames[i]);
            writer.Write(0);
            writer.Write(-1);
            writer.Write(-1);
            writer.Write(-1);
            writer.Write(0x14000000u + (uint)i + 1);
        }
        End(3);

        Begin(4);
        for (int i = 0; i < Properties; i++)
        {
            writer.Write(propertyNames[i]);
            writer.Write(-1);
            writer.Write(-1);
            writer.Write(0u);
            writer.Write(0x17000000u + (uint)i + 1);
        }
        End(4);

        Begin(5);
        for (int i = 0; i < Methods; i++)
        {
            writer.Write(methodNames[i]);
            writer.Write(i / 2);
            writer.Write(0);
            if (v31) writer.Write(0u);
            writer.Write(i);
            writer.Write(i == 3 ? 1 : -1);
            writer.Write(0x06000000u + (uint)i + 1);
            writer.Write((ushort)6);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
        }
        End(5);

        Begin(6);
        WriteDefault(writer, 0, 5, 0);
        WriteDefault(writer, 3, 6, 4);
        End(6);

        Begin(7);
        WriteDefault(writer, 1, 9, 0);
        WriteDefault(writer, 4, 10, 8);
        End(7);

        long beforePad = stream.Position;
        Pad8();
        int defaultPad = (int)(stream.Position - beforePad);
        Begin(8);
        for (int i = 0; i < 16; i++) writer.Write((byte)0xEE);
        End(8);

        Begin(9);
        WriteDefault(writer, 2, 11, 4);
        End(9);

        Begin(10);
        for (int i = 0; i < Parameters; i++)
        {
            writer.Write(paramNames[i]);
            writer.Write(0x08000000u + (uint)i + 1);
            writer.Write(0);
        }
        End(10);

        Begin(11);
        for (int i = 0; i < Fields; i++)
        {
            writer.Write(fieldNames[i]);
            writer.Write(0);
            writer.Write(0x04000000u + (uint)i + 1);
        }
        End(11);

        Begin(12);
        WriteGenericParameter(writer, 0, genericName, 1);
        WriteGenericParameter(writer, 1, genericName, 0);
        End(12);

        Begin(13);
        writer.Write(7);
        End(13);

        Begin(14);
        WriteContainer(writer, 0, 0, 0);
        WriteContainer(writer, 3, 1, 1);
        End(14);

        Begin(15);
        writer.Write(1);
        writer.Write(2);
        writer.Write(3);
        End(15);

        Begin(16);
        writer.Write(5);
        writer.Write(6);
        End(16);

        Begin(17);
        writer.Write(0x06000001u);
        writer.Write(0x06000002u);
        writer.Write(0x06000003u);
        End(17);

        Begin(18);
        writer.Write(5);
        writer.Write(0);
        writer.Write(6);
        writer.Write(8);
        End(18);

        Begin(19);
        for (int i = 0; i < Types; i++)
        {
            writer.Write(typeNames[i]);
            writer.Write(ns);
            writer.Write(i);
            writer.Write(-1);
            writer.Write(-1);
            writer.Write(-1);
            writer.Write(i == 0 ? 0 : -1);
            writer.Write(0x00100001u);
            writer.Write(2 * i);
            writer.Write(2 * i);
            writer.Write(i < Events ? i : 0);
            writer.Write(i < Properties ? i : 0);
            writer.Write(i == 0 ? 0 : i == 1 ? 2 : 0);
            writer.Write(i == 0 ? 0 : i == 1 ? 1 : 0);
            writer.Write(0);
            writer.Write(0);
            writer.Write((ushort)2);
            writer.Write((ushort)(i < Properties ? 1 : 0));
            writer.Write((ushort)2);
            writer.Write((ushort)(i < Events ? 1 : 0));
            writer.Write((ushort)(i == 0 ? 2 : i == 1 ? 1 : 0));
            writer.Write((ushort)(i == 0 ? 3 : 0));
            writer.Write((ushort)(i == 0 ? 1 : i == 1 ? 1 : 0));
            writer.Write((ushort)(i == 0 ? 2 : 0));
            writer.Write(0u);
            writer.Write(0x02000000u + (uint)i + 1);
        }
        End(19);

        Begin(20);
        for (int i = 0; i < Types; i++)
        {
            writer.Write(imageNames[i]);
            writer.Write(i);
            writer.Write(i);
            writer.Write(1u);
            writer.Write(i < 5 ? i : -1);
            writer.Write(i < 5 ? 1u : 0u);
            writer.Write(-1);
            writer.Write((uint)i + 1);
            writer.Write(2 * i);
            writer.Write(2u);
        }
        End(20);

        Begin(21);
        for (int i = 0; i < Types; i++)
        {
            writer.Write(i);
            writer.Write(0x20000001u + (uint)i);
            writer.Write(3 * i);
            writer.Write(3);
            writer.Write(assemblyNames[i]);
            writer.Write(-1);
            writer.Write(-1);
            writer.Write(0x8004u);
            writer.Write(0);
            writer.Write(0u);
            writer.Write(1);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(new byte[8]);
        }
        End(21);

        Begin(22);
        for (int i = 0; i < 30; i++)
        {
            writer.Write(1000 + i);
            writer.Write(i % 5);
        }
        End(22);

        Begin(23);
        for (int i = 0; i < Types; i++)
            for (int j = 0; j < 3; j++) writer.Write((i * 7 + j * 13 + 1) % Types);
        End(23);

        Begin(24);
        for (int i = 0; i < 800; i++) writer.Write((byte)(0x81 + i % 100));
        End(24);

        Begin(25);
        for (int i = 0; i < Types; i++)
            for (int j = 0; j < 2; j++)
            {
                writer.Write(0x02000000u + (uint)(2 * i + j + 1));
                writer.Write((uint)((2 * i + j) * 10));
            }
        writer.Write(0x20000000u);
        writer.Write(800u);
        End(25);

        Begin(26);
        for (int i = 0; i < 6; i++) writer.Write(2000 + i);
        End(26);

        Begin(27);
        writer.Write(0);
        writer.Write(2);
        writer.Write(2);
        writer.Write(2);
        writer.Write(4);
        writer.Write(2);
        End(27);

        Begin(28);
        End(28);

        Begin(29);
        End(29);

        Begin(30);
        for (int i = 0; i < 5; i++) writer.Write(i);
        End(30);

        writer.Flush();
        byte[] data = stream.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(data, 0xFAB11BAF);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), version);
        for (int table = 0; table < TableCount; table++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8 + 8 * table), offsets[table]);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12 + 8 * table), sizes[table]);
        }
        return new MetadataFixture(data, offsets, sizes, defaultPad);
    }

    private static void WriteDefault(BinaryWriter writer, int index, int type, int data)
    {
        writer.Write(index);
        writer.Write(type);
        writer.Write(data);
    }

    private static void WriteGenericParameter(BinaryWriter writer, int owner, int name, short constraintCount)
    {
        writer.Write(owner);
        writer.Write(name);
        writer.Write((short)0);
        writer.Write(constraintCount);
        writer.Write((ushort)owner);
        writer.Write((ushort)0);
    }

    private static void WriteContainer(BinaryWriter writer, int owner, int isMethod, int start)
    {
        writer.Write(owner);
        writer.Write(1);
        writer.Write(isMethod);
        writer.Write(start);
    }
}
