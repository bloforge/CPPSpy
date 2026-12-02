using System.Buffers.Binary;
using System.Text;
using CppSpy.Core;
using CppSpy.Core.Decompiler;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class NativeCallArgumentFormattingTests
{
    [Fact]
    public void PseudocodeShowsResolvedStringAnd32BitIntegerArguments()
    {
        uint[] words =
        [
            0x90000000,
            0x91040000,
            0x528000A1,
            0x94000002
        ];

        byte[] raw = new byte[0x106];
        var instructions = new[]
        {
            ("adrp", "x0, #0x1000"),
            ("add", "x0, x0, #0x100"),
            ("movz", "w1, #5"),
            ("bl", "#0x1014")
        };

        var function = new Function
        {
            Addr = 0x1000,
            Size = (ulong)(words.Length * sizeof(uint)),
            Name = "sub_1000",
            Demangled = "Demo.Network.Connect"
        };
        var callee = new Function
        {
            Addr = 0x1014,
            Size = sizeof(uint),
            Name = "Demo.Network.Send$Send",
            Demangled = "Demo.Network.Send"
        };

        for (int i = 0; i < words.Length; i++)
        {
            byte[] bytes = new byte[sizeof(uint)];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, words[i]);
            bytes.CopyTo(raw, i * sizeof(uint));
            function.Instructions.Add(new Instruction(
                function.Addr + (ulong)i * sizeof(uint),
                bytes.ToArray(),
                instructions[i].Item1,
                instructions[i].Item2));
        }

        Encoding.UTF8.GetBytes("hello\0").CopyTo(raw, 0x100);

        var image = new BinaryImage
        {
            Path = "native-call-arguments-fixture.so",
            BaseAddr = 0x1000,
            Sections = Array.Empty<Section>(),
            Segments =
            [
                new Segment("LOAD", 0x1000, 0, (ulong)raw.Length, (ulong)raw.Length, "R-X")
            ],
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = [function, callee],
            Strings =
            [
                new DetectedString(0x1100, 0x100, "hello", StringEncoding.Utf8)
            ]
        };

        string pseudocode = PseudoC.Generate(image, function);

        Assert.Contains("Demo.Network.Connect(", pseudocode);
        Assert.Contains("Demo.Network.Send(\"hello\", 5)", pseudocode);
        Assert.DoesNotContain("sub_1000(", pseudocode);
    }
}
