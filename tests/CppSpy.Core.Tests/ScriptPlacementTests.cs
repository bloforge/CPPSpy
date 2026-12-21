using System.Buffers.Binary;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptPlacementTests
{
    private const uint Ret = 0xD65F03C0;
    private const uint BlPlaceholder = 0x94000000;

    private static uint Word(byte[] bytes, ulong origin, ulong address) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)(address - origin)));

    private static ulong BranchTarget(uint word, ulong site) => site + (ulong)((long)((int)(word << 6) >> 6) * 4);

    [Fact]
    public void MethodsAreLaidOutOneAfterTheOtherOnSixteenByteBoundaries()
    {
        var methods = new[] { new ScriptCode([Ret, Ret], []), new ScriptCode([Ret, Ret, Ret], []) };

        var (addresses, end) = ScriptPlacement.Layout(methods, 0x1000);

        Assert.Equal(new ulong[] { 0x1000, 0x1010 }, addresses);
        Assert.Equal(0x1020UL, end);
    }

    [Fact]
    public void TheFirstMethodCanBeFixedAtTheStart()
    {
        var methods = new[] { new ScriptCode([Ret], []), new ScriptCode([Ret], []) };

        var (addresses, _) = ScriptPlacement.Layout(methods, 0x1000, first: 1);

        Assert.Equal(new ulong[] { 0x1010, 0x1000 }, addresses);
    }

    [Fact]
    public void ACallToAnotherMethodOfTheScriptIsPatchedToItsAddress()
    {
        var methods = new[] { new ScriptCode([BlPlaceholder], [new Fixup(0, FixupKind.CallScript, 1)]), new ScriptCode([Ret], []) };
        var (addresses, end) = ScriptPlacement.Layout(methods, 0x1000);
        var bytes = new byte[ScriptPlacement.Size(methods)];

        var written = ScriptPlacement.Write(bytes, 0x1000, methods, addresses, end, 0x1000);

        Assert.True(written.IsOk, written.Error);
        Assert.Equal(0x1010UL, BranchTarget(Word(bytes, 0x1000, 0x1000), 0x1000));
    }

    [Fact]
    public void AFarCallGoesThroughAVeneerPlacedAfterTheMethods()
    {
        ulong far = 0x1000 + (1UL << 28);
        var methods = new[] { new ScriptCode([BlPlaceholder], [new Fixup(0, FixupKind.Call, (long)far)]) };
        var (addresses, end) = ScriptPlacement.Layout(methods, 0x1000);
        var bytes = new byte[ScriptPlacement.Size(methods)];

        var written = ScriptPlacement.Write(bytes, 0x1000, methods, addresses, end, 0x1000);

        Assert.True(written.IsOk, written.Error);
        ulong veneer = BranchTarget(Word(bytes, 0x1000, 0x1000), 0x1000);
        Assert.Equal(end, veneer);
        Assert.Equal(0x58000051u, Word(bytes, 0x1000, veneer));
        Assert.Equal(far, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)(veneer - 0x1000 + 8))));
    }
}
