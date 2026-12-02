using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

public static class CallAnalysisProcessingLayer
{
    public static IReadOnlyDictionary<int, MethodCalls> Process(Il2CppProgram program, CancellationToken cancellationToken = default)
    {
        var image = program.Image;
        var methodsByAddress = MethodsByAddress(program);
        var keyFunctionAddresses = new RuntimeRoles(image);
        var exportedFunctions = image.Exports.Select(export => export.Addr).ToHashSet();
        var callCounts = new Dictionary<ulong, int>();
        var unknownCalls = new Dictionary<int, int>();
        var deduplicatedCalls = new Dictionary<int, int>();
        var callsDictionary = new Dictionary<int, HashSet<int>>();

        foreach (var method in program.Methods)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (method.Address == 0 || image.FunctionAt(method.Address) is not { } function || function.Addr != method.Address) continue;
            foreach (var xRef in image.XRefs.FromRange(function.Addr, function.End))
            {
                if (CallTarget(image, function, xRef) is not { } address) continue;
                if (methodsByAddress.TryGetValue(address, out var list))
                {
                    callCounts[address] = callCounts.GetValueOrDefault(address) + 1;
                    if (TryGetCommonMethodFromList(list, out int calledMethod))
                    {
                        if (!callsDictionary.TryGetValue(method.Index, out var calls)) callsDictionary[method.Index] = calls = new HashSet<int>();
                        calls.Add(calledMethod);
                    }
                    else deduplicatedCalls[method.Index] = deduplicatedCalls.GetValueOrDefault(method.Index) + 1;
                }
                else if (keyFunctionAddresses.Lookup(address) is null && !exportedFunctions.Contains(address))
                {
                    unknownCalls[method.Index] = unknownCalls.GetValueOrDefault(method.Index) + 1;
                }
            }
        }

        var results = new Dictionary<int, MethodCalls>();
        foreach (var method in program.Methods)
        {
            if (method.Address == 0) continue;
            results[method.Index] = new MethodCalls(
                callCounts.GetValueOrDefault(method.Address),
                callsDictionary.TryGetValue(method.Index, out var calls) ? calls.ToList() : Array.Empty<int>(),
                unknownCalls.GetValueOrDefault(method.Index),
                deduplicatedCalls.GetValueOrDefault(method.Index),
                methodsByAddress[method.Address].Count > 1);
        }
        return results;
    }

    private static Dictionary<ulong, List<int>> MethodsByAddress(Il2CppProgram program)
    {
        var methodsByAddress = new Dictionary<ulong, List<int>>();
        foreach (var method in program.Methods)
            if (method.Address != 0) Add(methodsByAddress, method.Address, method.Index);
        foreach (var genericMethod in program.GenericMethods)
            Add(methodsByAddress, genericMethod.Address, genericMethod.MethodDefIndex);
        return methodsByAddress;
    }

    private static void Add(Dictionary<ulong, List<int>> methodsByAddress, ulong address, int methodIndex)
    {
        if (!methodsByAddress.TryGetValue(address, out var list)) methodsByAddress[address] = list = new List<int>();
        list.Add(methodIndex);
    }

    private static ulong? CallTarget(BinaryImage image, Function function, XRef xRef)
    {
        if (xRef.Kind == XRefKind.Call) return xRef.Dst;
        if (xRef.Kind != XRefKind.Jump || function.Contains(xRef.Dst)) return null;
        return image.ReadAt(xRef.Src, 4) is { Length: 4 } memory && A64.IsB(BinaryPrimitives.ReadUInt32LittleEndian(memory.Span)) ? xRef.Dst : null;
    }

    private static bool TryGetCommonMethodFromList(List<int> methods, out int commonMethod)
    {
        commonMethod = methods[0];
        for (int i = 1; i < methods.Count; i++)
            if (methods[i] != commonMethod) return false;
        return true;
    }
}
