using System.Buffers.Binary;
using System.IO;
using CppSpy.Core.Analysis;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class PseudoCDumpTests
{
    private const ulong Base = 0x100000;
    private const uint Ret = 0xD65F03C0;
    private const uint MovX0One = 0xD2800020;
    private const uint MovX1Two = 0xD2800041;

    private static BinaryImage Image(uint[] words, params (string Name, int Start, int Length, bool Plt)[] functions)
    {
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = functions
                .Select(f => new Function { Addr = Base + (ulong)f.Start * 4, Size = (ulong)f.Length * 4, Name = f.Name, IsPlt = f.Plt })
                .ToList(),
        };
    }

    private static uint[] Words() => new[] { MovX0One, Ret, MovX1Two, Ret, Ret, Ret };

    private static BinaryImage Sample() => Image(Words(), ("first", 0, 2, false), ("second", 2, 2, false), ("stub", 4, 1, true));

    private static string Body(BinaryImage image, Function function)
    {
        var fresh = new Function { Addr = function.Addr, Size = function.Size, Name = function.Name };
        Analyzer.Prepare(image, fresh).Unwrap();
        string text = PseudoC.Generate(image, fresh);
        return text[PseudoC.Banner.Length..].TrimStart('\r', '\n');
    }

    [Fact]
    public void TargetsSkipPltStubsAndAreOrderedByAddress()
    {
        var image = Image(Words(), ("second", 2, 2, false), ("stub", 4, 1, true), ("first", 0, 2, false));
        Assert.Equal(new[] { "first", "second" }, PseudoCDump.Targets(image).Select(f => f.Name));
    }

    [Fact]
    public void WriteEmitsEachFunctionInAddressOrderWithTheSameBodyAsPseudoC()
    {
        var image = Sample();
        var functions = PseudoCDump.Targets(image);
        using var writer = new StringWriter();

        PseudoCDump.Write(image, functions, writer, null, CancellationToken.None);

        var expected = new System.Text.StringBuilder(PseudoC.Banner + "\n\n");
        foreach (var function in functions)
            expected.Append($"// 0x{function.Addr:X} {function.DisplayName}\n{Body(image, function)}\n\n");
        Assert.Equal(expected.ToString(), writer.ToString());
        Assert.Contains("uint64_t first(void)", writer.ToString());
        Assert.Contains("void second(void)", writer.ToString());
    }

    [Fact]
    public void WriteLeavesFunctionsUndisassembled()
    {
        var image = Sample();
        var functions = PseudoCDump.Targets(image);

        PseudoCDump.Write(image, functions, TextWriter.Null, null, CancellationToken.None);

        Assert.All(functions, function => Assert.False(function.IsDisassembled));
    }

    [Fact]
    public void WriteStopsWhenCancelled()
    {
        var image = Sample();
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            PseudoCDump.Write(image, PseudoCDump.Targets(image), TextWriter.Null, null, cancel.Token));
    }

    [Fact]
    public void SortedStringsAreOrderedByAddressAndRebuiltWhenTheListChanges()
    {
        var image = Sample();
        image.Strings = new List<DetectedString>
        {
            new(Base + 0x40, 0x40, "b", StringEncoding.Utf8),
            new(Base + 0x10, 0x10, "a", StringEncoding.Utf8),
        };

        Assert.Equal(new[] { Base + 0x10, Base + 0x40 }, image.SortedStrings.Select(s => s.Addr));
        Assert.Same(image.SortedStrings, image.SortedStrings);

        image.Strings = new List<DetectedString> { new(Base + 0x80, 0x80, "c", StringEncoding.Utf8) };

        Assert.Equal(new[] { Base + 0x80 }, image.SortedStrings.Select(s => s.Addr));
    }
}
