using System.Buffers.Binary;
using System.Text;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class NativeStringReferenceScannerTests
{
    [Fact]
    public void FindsStringPassedThroughAdrpAndAdd()
    {
        byte[] raw = new byte[0x106];
        var image = CreateImage(
            raw,
            [0x90000000, 0x91040000, 0x94000002],
            stringAddress: 0x1100,
            stringOffset: 0x100);

        var references = XRefBuilder.Build(image, TestContext.Current.CancellationToken).To(0x1100);

        Assert.Contains(references, reference =>
            reference.Src == 0x1008 && reference.Kind == XRefKind.Data);
    }

    [Fact]
    public void FollowsRegisterMoveIntoCallArgument()
    {
        byte[] raw = new byte[0x106];
        var image = CreateImage(
            raw,
            [0x90000000, 0x91040000, 0xAA0003E1, 0x94000001],
            stringAddress: 0x1100,
            stringOffset: 0x100);

        var references = XRefBuilder.Build(image, TestContext.Current.CancellationToken).To(0x1100);

        Assert.Single(references, reference =>
            reference.Src == 0x100C && reference.Kind == XRefKind.Data);
    }

    [Fact]
    public void ResolvesStringPointerLoadedFromStaticData()
    {
        byte[] raw = new byte[0x46];
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(0x20, sizeof(ulong)), 0x1040);
        var image = CreateImage(
            raw,
            [0x90000008, 0xF9401100, 0x94000002],
            stringAddress: 0x1040,
            stringOffset: 0x40);

        var references = XRefBuilder.Build(image, TestContext.Current.CancellationToken).To(0x1040);

        Assert.Contains(references, reference =>
            reference.Src == 0x1004 && reference.Kind == XRefKind.Data);
        Assert.Contains(references, reference =>
            reference.Src == 0x1008 && reference.Kind == XRefKind.Data);
    }

    [Fact]
    public void DoesNotKeepAStringPointerAfterItsRegisterIsOverwritten()
    {
        byte[] raw = new byte[0x106];
        var image = CreateImage(
            raw,
            [0x90000000, 0x91040000, 0xF9400020, 0x94000001],
            stringAddress: 0x1100,
            stringOffset: 0x100);

        var references = XRefBuilder.Build(image, TestContext.Current.CancellationToken).To(0x1100);

        Assert.DoesNotContain(references, reference =>
            reference.Src == 0x100C && reference.Kind == XRefKind.Data);
    }

    [Fact]
    public void ResolvesStringPointerFromRelocation()
    {
        byte[] raw = new byte[0x46];
        var image = CreateImage(
            raw,
            [0x90000008, 0xF9401100, 0x94000002],
            stringAddress: 0x1040,
            stringOffset: 0x40,
            relocations: new RelocationTable([0x1020], [0x1040]));

        var references = XRefBuilder.Build(image, TestContext.Current.CancellationToken).To(0x1040);

        Assert.Contains(references, reference =>
            reference.Src == 0x1008 && reference.Kind == XRefKind.Data);
    }

    [Fact]
    public void ResolvesStringPointerFromLiteralLoad()
    {
        byte[] raw = new byte[0x46];
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(0x20, sizeof(ulong)), 0x1040);
        var image = CreateImage(
            raw,
            [0x58000100, 0x94000003],
            stringAddress: 0x1040,
            stringOffset: 0x40);

        var references = XRefBuilder.Build(image, TestContext.Current.CancellationToken).To(0x1040);

        Assert.Contains(references, reference =>
            reference.Src == 0x1000 && reference.Kind == XRefKind.Data);
        Assert.Contains(references, reference =>
            reference.Src == 0x1004 && reference.Kind == XRefKind.Data);
    }

    private static BinaryImage CreateImage(
        byte[] raw,
        uint[] instructions,
        ulong stringAddress,
        int stringOffset,
        RelocationTable? relocations = null)
    {
        for (int i = 0; i < instructions.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * sizeof(uint), sizeof(uint)), instructions[i]);

        Encoding.UTF8.GetBytes("hello\0").CopyTo(raw, stringOffset);

        return new BinaryImage
        {
            Path = "native-string-fixture.so",
            BaseAddr = 0x1000,
            Sections = Array.Empty<Section>(),
            Segments =
            [
                new Segment("LOAD", 0x1000, 0, (ulong)raw.Length, (ulong)raw.Length, "R-X")
            ],
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Relocations = relocations ?? RelocationTable.Empty,
            Functions =
            [
                new Function
                {
                    Addr = 0x1000,
                    Size = (ulong)(instructions.Length * sizeof(uint)),
                    Name = "fixture"
                }
            ],
            Strings =
            [
                new DetectedString(stringAddress, (ulong)stringOffset, "hello", StringEncoding.Utf8)
            ]
        };
    }
}
