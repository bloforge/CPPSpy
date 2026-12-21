using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class CodeRegistrationGrowthTests
{
    private const ulong CodeRegistration = 0x800, InvokerPair = 0x7B0, InvokerArray = 0x7C0, ModuleArray = 0x880, Module = 0x900, NameAt = 0x980, MethodPointers = 0x9C0, InvokerIndices = 0xA00;
    private const ulong OldStub0 = 0x600, OldStub1 = 0x610;

    private static byte[] MakeLibrary(params (ulong Slot, ulong Target)[] pointers)
    {
        var raw = new byte[0x1000];
        raw[0] = 0x7F; raw[1] = (byte)'E'; raw[2] = (byte)'L'; raw[3] = (byte)'F';
        raw[4] = 2; raw[5] = 1; raw[6] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(16), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(18), 183);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), 0x40);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(52), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(54), 56);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(56), 2);
        WritePhdr(raw, 0x40, 1, 7, 0, (ulong)raw.Length, 0x1000);
        WritePhdr(raw, 0x40 + 56, 2, 6, 0x100, 0x40, 8);
        long[] dynamic = [7, 0x200, 8, 24L * pointers.Length, 9, 24, 0, 0];
        for (int i = 0; i < dynamic.Length; i += 2)
        {
            BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(0x100 + i * 8), dynamic[i]);
            BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(0x108 + i * 8), dynamic[i + 1]);
        }
        for (int i = 0; i < pointers.Length; i++)
        {
            int at = 0x200 + i * 24;
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at), pointers[i].Slot);
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 8), ElfTransaction.RelativeType);
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 16), pointers[i].Target);
        }
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan((int)CodeRegistration), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan((int)InvokerPair), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan((int)Module + 8), 2);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((int)InvokerIndices), 0);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((int)InvokerIndices + 4), 1);
        Encoding.ASCII.GetBytes("Assembly-CSharp.dll").CopyTo(raw, (int)NameAt);
        return raw;
    }

    private static (ulong Slot, ulong Target)[] Pointers() =>
    [
        (CodeRegistration + 8, ModuleArray),
        (ModuleArray, Module),
        (Module, NameAt),
        (Module + 0x10, MethodPointers),
        (Module + 0x28, InvokerIndices),
        (InvokerPair + 8, InvokerArray),
        (InvokerArray, OldStub0),
        (InvokerArray + 8, OldStub1),
        (MethodPointers, OldStub0),
        (MethodPointers + 8, OldStub1),
    ];

    private static Il2CppRegistration Registration() => new()
    {
        CodeRegistration = CodeRegistration,
        InvokerPointers = InvokerArray,
        InvokerPointersCount = 2,
        Modules = [new CodeGenModule("Assembly-CSharp.dll", Module, 2, MethodPointers)],
    };

    private static byte[] Grow(IReadOnlyList<ScriptModuleMethod> methodsWithCode, Il2CppRegistration? registration = null, string name = "CppSpyScripts.dll", byte[]? raw = null)
    {
        raw ??= MakeLibrary(Pointers());
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var transaction = new ElfTransaction(raw);
        var result = CodeRegistrationGrowth.AddModules(transaction, image, registration ?? Registration(), [new ScriptModule(name, methodsWithCode)]);
        Assert.True(result.IsOk, result.Error);
        return transaction.Commit().Value!;
    }

    [Fact]
    public void NewModuleIsAppendedWithItsMethodPointersAndInvokers()
    {
        var transaction = new ElfTransaction(MakeLibrary(Pointers()));
        ulong code = transaction.AddCode([0xC0, 0x03, 0x5F, 0xD6]).Value;
        var raw = transaction.Commit().Value!;

        var methods = new[] { new ScriptModuleMethod(code, true, []), new ScriptModuleMethod(0, false, [new ScriptArgument(ScriptArgumentKind.Integer32)]), new ScriptModuleMethod(code, true, []) };
        var grown = Grow(methods, raw: raw);
        var image = ElfLoader.Load(grown, "lib.so").Value!;
        var reader = new PtrReader(image);

        Assert.Equal(2UL, reader.U64(CodeRegistration));
        ulong secondModule = reader.Ptr(reader.Ptr(CodeRegistration + 8) + 8);
        Assert.Equal(3UL, reader.U32(secondModule + 8));
        Assert.Equal("CppSpyScripts.dll", reader.CString(reader.Ptr(secondModule)));
        ulong pointers = reader.Ptr(secondModule + 0x10), indices = reader.Ptr(secondModule + 0x28);
        Assert.Equal(code, reader.Ptr(pointers));
        Assert.Equal(0UL, reader.Ptr(pointers + 8));
        Assert.Equal(code, reader.Ptr(pointers + 16));
        Assert.Equal(2, reader.I32(indices));
        Assert.Equal(-1, reader.I32(indices + 4));
        Assert.Equal(2, reader.I32(indices + 8));
    }

    [Fact]
    public void InvokerTableGrowsByOneEntryPerNewShape()
    {
        const ulong code = 0x5000;
        var grown = Grow([new ScriptModuleMethod(code, true, []), new ScriptModuleMethod(code, true, []), new ScriptModuleMethod(code, false, [new ScriptArgument(ScriptArgumentKind.Reference)])]);
        var reader = new PtrReader(ElfLoader.Load(grown, "lib.so").Value!);

        Assert.Equal(4UL, reader.U64(InvokerPair));
        ulong array = reader.Ptr(InvokerPair + 8);
        Assert.Equal(OldStub0, reader.Ptr(array));
        Assert.Equal(OldStub1, reader.Ptr(array + 8));
        var stubBytes = Enumerable.Range(0, 4).Select(i => reader.U32(reader.Ptr(array + 16) + (ulong)i * 4)).ToArray();
        Assert.Equal(InvokerStubBuilder.Build(true, []).Value![0], stubBytes[0]);
        Assert.NotEqual(0UL, reader.Ptr(array + 24));
    }

    [Fact]
    public void MethodWithoutCodeGetsNoInvokerIndex()
    {
        var grown = Grow([new ScriptModuleMethod(0, true, []), new ScriptModuleMethod(0x5000, true, [])]);
        var reader = new PtrReader(ElfLoader.Load(grown, "lib.so").Value!);
        ulong secondModule = reader.Ptr(reader.Ptr(CodeRegistration + 8) + 8);

        Assert.Equal(-1, reader.I32(reader.Ptr(secondModule + 0x28)));
        Assert.Equal(2, reader.I32(reader.Ptr(secondModule + 0x28) + 4));
    }

    [Fact]
    public void SeveralModulesAreAppendedInOneTransaction()
    {
        var raw = MakeLibrary(Pointers());
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var transaction = new ElfTransaction(raw);
        var result = CodeRegistrationGrowth.AddModules(transaction, image, Registration(),
        [
            new ScriptModule("First.dll", [new ScriptModuleMethod(0x5000, true, [])]),
            new ScriptModule("Second.dll", [new ScriptModuleMethod(0x5008, false, [new ScriptArgument(ScriptArgumentKind.Integer32)])]),
        ]);
        Assert.True(result.IsOk, result.Error);
        var reader = new PtrReader(ElfLoader.Load(transaction.Commit().Value!, "lib.so").Value!);

        Assert.Equal(3UL, reader.U64(CodeRegistration));
        ulong modules = reader.Ptr(CodeRegistration + 8);
        Assert.Equal("First.dll", reader.CString(reader.Ptr(reader.Ptr(modules + 8))));
        Assert.Equal("Second.dll", reader.CString(reader.Ptr(reader.Ptr(modules + 16))));
        Assert.Equal(4UL, reader.U64(InvokerPair));
    }

    [Fact]
    public void DuplicateModuleNameIsRefused()
    {
        var raw = MakeLibrary(Pointers());
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var result = CodeRegistrationGrowth.AddModules(new ElfTransaction(raw), image, Registration(), [new ScriptModule("Assembly-CSharp.dll", [new ScriptModuleMethod(0x5000, true, [])])]);

        Assert.False(result.IsOk);
        Assert.Contains("already registered", result.Error);
    }

    [Fact]
    public void ModuleCountThatDoesNotMatchTheTableIsRefused()
    {
        var raw = MakeLibrary(Pointers());
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan((int)CodeRegistration), 3);
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var result = CodeRegistrationGrowth.AddModules(new ElfTransaction(raw), image, Registration(), [new ScriptModule("CppSpyScripts.dll", [new ScriptModuleMethod(0x5000, true, [])])]);

        Assert.False(result.IsOk);
        Assert.Contains("module count", result.Error);
    }

    [Fact]
    public void EmptyModuleIsRefused()
    {
        var raw = MakeLibrary(Pointers());
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        Assert.False(CodeRegistrationGrowth.AddModules(new ElfTransaction(raw), image, Registration(), [new ScriptModule("CppSpyScripts.dll", [])]).IsOk);
    }

    private static void WritePhdr(byte[] raw, int at, uint type, uint flags, ulong offset, ulong size, ulong align)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at), type);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at + 4), flags);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 8), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 16), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 24), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 32), size);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 40), size);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 48), align);
    }
}
