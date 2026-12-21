using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Metadata;

public static class CodeRegistrationGrowth
{
    private const int PointerSize = 8, ModuleSize = 0x60, PairSearchRange = 0x200;
    private const uint NoInvoker = uint.MaxValue;
    private const ulong MethodCountOffset = 8, MethodPointersOffset = 0x10, InvokerIndicesOffset = 0x28;

    public static Result<bool> AddModules(ElfTransaction transaction, BinaryImage image, Il2CppRegistration registration, IReadOnlyList<ScriptModule> modules)
    {
        if (modules.Count == 0) return Result<bool>.Fail("no modules to register");
        var names = new HashSet<string>(registration.Modules.Select(module => module.Name), StringComparer.Ordinal);
        foreach (var module in modules)
        {
            if (string.IsNullOrEmpty(module.Name) || module.Name.Contains('\0')) return Result<bool>.Fail("module name is empty or has a null character");
            if (module.Methods.Count == 0) return Result<bool>.Fail($"module {module.Name} has no methods");
            if (!names.Add(module.Name)) return Result<bool>.Fail($"module {module.Name} is already registered");
        }
        var reader = new PtrReader(image);
        if (registration.CodeRegistration == 0 || (long)reader.U64(registration.CodeRegistration) != registration.Modules.Count)
            return Result<bool>.Fail("code registration module count does not match");
        if (FindInvokerPair(reader, registration) is not { } invokerPair) return Result<bool>.Fail("invoker table pair not found in code registration");

        var shapes = new Dictionary<string, uint>(StringComparer.Ordinal);
        var stubs = new List<ulong>();
        var invokerIndices = new List<uint[]>();
        foreach (var module in modules)
        {
            var indices = new uint[module.Methods.Count];
            for (int i = 0; i < module.Methods.Count; i++)
            {
                var method = module.Methods[i];
                if (method.Code == 0)
                {
                    indices[i] = NoInvoker;
                    continue;
                }
                string key = ShapeKey(method);
                if (!shapes.TryGetValue(key, out uint index))
                {
                    var words = InvokerStubBuilder.Build(method.Instance, method.Arguments);
                    if (!words.IsOk) return Result<bool>.Fail(words.Error!);
                    var stub = transaction.AddCode(Bytes(words.Value!));
                    if (!stub.IsOk) return Result<bool>.Fail(stub.Error!);
                    index = (uint)(registration.InvokerPointersCount + stubs.Count);
                    shapes[key] = index;
                    stubs.Add(stub.Value);
                }
                indices[i] = index;
            }
            invokerIndices.Add(indices);
        }

        var invokers = Invokers(transaction, reader, registration, stubs);
        if (!invokers.IsOk) return Result<bool>.Fail(invokers.Error!);
        transaction.Write(invokerPair, CountBytes(registration.InvokerPointersCount + stubs.Count));
        transaction.Pointer(invokerPair + PointerSize, invokers.Value);

        var added = new List<ulong>();
        for (int m = 0; m < modules.Count; m++)
        {
            var module = Module(transaction, modules[m], invokerIndices[m]);
            if (!module.IsOk) return Result<bool>.Fail(module.Error!);
            added.Add(module.Value);
        }
        var table = Modules(transaction, registration, added);
        if (!table.IsOk) return Result<bool>.Fail(table.Error!);
        transaction.Write(registration.CodeRegistration, CountBytes(registration.Modules.Count + added.Count));
        transaction.Pointer(registration.CodeRegistration + PointerSize, table.Value);
        return Result<bool>.Ok(true);
    }

    private static ulong? FindInvokerPair(PtrReader reader, Il2CppRegistration registration)
    {
        ulong found = 0;
        int matches = 0;
        ulong start = registration.CodeRegistration > PairSearchRange ? registration.CodeRegistration - PairSearchRange : 0;
        for (ulong at = start; at <= registration.CodeRegistration + PairSearchRange; at += PointerSize)
        {
            if (!reader.IsMapped(at, 16) || reader.U64(at) != (ulong)registration.InvokerPointersCount || reader.Ptr(at + PointerSize) != registration.InvokerPointers) continue;
            found = at;
            matches++;
        }
        return matches == 1 ? found : null;
    }

    private static Result<ulong> Invokers(ElfTransaction transaction, PtrReader reader, Il2CppRegistration registration, IReadOnlyList<ulong> added)
    {
        long count = registration.InvokerPointersCount;
        var array = transaction.AddData((int)((count + added.Count) * PointerSize), PointerSize);
        if (!array.IsOk) return array;
        for (long i = 0; i < count; i++)
        {
            ulong slot = registration.InvokerPointers + (ulong)i * PointerSize;
            if (!reader.IsMapped(slot, PointerSize)) return Result<ulong>.Fail("invoker table lies outside the file");
            ulong target = reader.Ptr(slot);
            if (target != 0) transaction.Pointer(array.Value + (ulong)i * PointerSize, target);
        }
        for (int i = 0; i < added.Count; i++) transaction.Pointer(array.Value + (ulong)(count + i) * PointerSize, added[i]);
        return array;
    }

    private static Result<ulong> Module(ElfTransaction transaction, ScriptModule module, uint[] invokerIndices)
    {
        var bytes = Encoding.UTF8.GetBytes(module.Name + "\0");
        var nameAddress = transaction.AddData(bytes.Length, 1);
        if (!nameAddress.IsOk) return nameAddress;
        transaction.Write(nameAddress.Value, bytes);

        var pointers = transaction.AddData(module.Methods.Count * PointerSize, PointerSize);
        if (!pointers.IsOk) return pointers;
        for (int i = 0; i < module.Methods.Count; i++)
            if (module.Methods[i].Code != 0) transaction.Pointer(pointers.Value + (ulong)i * PointerSize, module.Methods[i].Code);

        var indices = transaction.AddData(module.Methods.Count * 4, 8);
        if (!indices.IsOk) return indices;
        var indexBytes = new byte[module.Methods.Count * 4];
        for (int i = 0; i < module.Methods.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(indexBytes.AsSpan(i * 4), invokerIndices[i]);
        transaction.Write(indices.Value, indexBytes);

        var record = transaction.AddData(ModuleSize, PointerSize);
        if (!record.IsOk) return record;
        transaction.Pointer(record.Value, nameAddress.Value);
        transaction.Write(record.Value + MethodCountOffset, CountBytes(module.Methods.Count));
        transaction.Pointer(record.Value + MethodPointersOffset, pointers.Value);
        transaction.Pointer(record.Value + InvokerIndicesOffset, indices.Value);
        return record;
    }

    private static Result<ulong> Modules(ElfTransaction transaction, Il2CppRegistration registration, IReadOnlyList<ulong> added)
    {
        int count = registration.Modules.Count;
        var array = transaction.AddData((count + added.Count) * PointerSize, PointerSize);
        if (!array.IsOk) return array;
        for (int i = 0; i < count; i++) transaction.Pointer(array.Value + (ulong)i * PointerSize, registration.Modules[i].Address);
        for (int i = 0; i < added.Count; i++) transaction.Pointer(array.Value + (ulong)(count + i) * PointerSize, added[i]);
        return array;
    }

    private static string ShapeKey(ScriptModuleMethod method) =>
        (method.Instance ? "i" : "s") + string.Join(",", method.Arguments.Select(a => $"{a.Kind}:{a.Count}"));

    private static byte[] Bytes(uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        return bytes;
    }

    private static byte[] CountBytes(long count)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, count);
        return bytes;
    }
}
