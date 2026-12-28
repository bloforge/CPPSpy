using System.Buffers.Binary;
using System.Collections.Concurrent;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Decompiler;

public enum RuntimeRole
{
    None,
    ObjectNew,
    Box,
    Unbox,
    ClassInit,
    Throw,
    ArrayNew,
    ArrayNewElement,
    StringNew,
    WriteBarrier,
    TypeGetObject,
    ResolveIcall,
    Other,
    MemoryBarrier,
}

public sealed record RoleInfo(RuntimeRole Role, string Name);

public sealed class RuntimeRoles
{
    private readonly BinaryImage _image;
    private readonly Dictionary<ulong, RoleInfo> _byTerminal = new();
    private readonly ConcurrentDictionary<ulong, ulong> _terminal = new();
    private readonly ConcurrentDictionary<ulong, RoleInfo?> _shapes = new();

    private static readonly Dictionary<string, RuntimeRole> Known = new()
    {
        ["il2cpp_object_new"] = RuntimeRole.ObjectNew,
        ["il2cpp_value_box"] = RuntimeRole.Box,
        ["il2cpp_object_unbox"] = RuntimeRole.Unbox,
        ["mono_object_unbox"] = RuntimeRole.Unbox,
        ["il2cpp_runtime_class_init"] = RuntimeRole.ClassInit,
        ["il2cpp_raise_exception"] = RuntimeRole.Throw,
        ["il2cpp_array_new_specific"] = RuntimeRole.ArrayNew,
        ["il2cpp_array_new"] = RuntimeRole.ArrayNewElement,
        ["il2cpp_string_new"] = RuntimeRole.StringNew,
        ["il2cpp_string_new_len"] = RuntimeRole.StringNew,
        ["il2cpp_string_new_utf16"] = RuntimeRole.StringNew,
        ["il2cpp_gc_wbarrier_set_field"] = RuntimeRole.WriteBarrier,
        ["il2cpp_type_get_object"] = RuntimeRole.TypeGetObject,
        ["il2cpp_resolve_icall"] = RuntimeRole.ResolveIcall,
    };

    public RuntimeRoles(BinaryImage image)
    {
        _image = image;
        foreach (var export in image.Exports)
        {
            if (export.Size == 0 || export.Size > 96 || image.SectionAt(export.Addr) is not { IsExec: true }) continue;
            if (!export.Name.StartsWith("il2cpp_", StringComparison.Ordinal) && !export.Name.StartsWith("mono_", StringComparison.Ordinal)) continue;
            ulong target = ExportTarget(export.Addr, (int)export.Size);
            if (target == 0)
            {
                if (export.Name.Contains("unbox", StringComparison.Ordinal) && IsValueAddressStub(ReadWords(export.Addr, (int)export.Size))) _byTerminal.TryAdd(export.Addr, new RoleInfo(RuntimeRole.Unbox, export.Name));
                continue;
            }
            ulong terminal = Terminal(target);
            var role = Known.TryGetValue(export.Name, out var knownRole) ? knownRole : RuntimeRole.Other;

            if (!_byTerminal.TryGetValue(terminal, out var existing) || (existing.Role == RuntimeRole.Other && role != RuntimeRole.Other))
                _byTerminal[terminal] = new RoleInfo(role, export.Name);
        }
    }

    public int Count => _byTerminal.Count;

    public RoleInfo? Lookup(ulong address)
    {
        ulong terminal = _terminal.GetOrAdd(address, Terminal);
        return _byTerminal.GetValueOrDefault(terminal) ?? _shapes.GetOrAdd(terminal, Shape);
    }

    private RoleInfo? Shape(ulong address)
    {
        var words = ReadWords(address, ShapeWords * 4);
        if (IsMemoryBarrier(words)) return new RoleInfo(RuntimeRole.MemoryBarrier, MemoryBarrierName);
        if (IsExceptionRaise(words, address, ImportName)) return new RoleInfo(RuntimeRole.Throw, RaiseName);
        if (RaiseStubTarget(words, address) is { } target && IsExceptionRaise(ReadWords(target, ShapeWords * 4), target, ImportName)) return new RoleInfo(RuntimeRole.Throw, RaiseName);
        return null;
    }

    private string? ImportName(ulong address)
    {
        if (_image.FunctionAt(address) is { IsPlt: true } function && function.Addr == address)
            return function.Name.EndsWith("@plt", StringComparison.Ordinal) ? function.Name[..^4] : function.Name;
        foreach (var import in _image.Imports)
            if (import.PltAddr == address) return import.Name;
        return null;
    }

    private const int ShapeWords = 16;
    private const string MemoryBarrierName = "il2cpp_codegen_memory_barrier";
    internal const string RaiseName = "il2cpp_codegen_raise_exception";
    private const uint DmbIsh = 0xD5033BBF;
    private const uint PushLink = 0xF81F0FFE;
    private const uint MoveEightToW0 = 0x52800100;

    internal static bool IsMemoryBarrier(IReadOnlyList<uint> words) =>
        words.Count >= 2 && words[0] == DmbIsh && A64.IsRet(words[1]);

    internal static ulong? RaiseStubTarget(IReadOnlyList<uint> words, ulong address)
    {
        if (words.Count == 0 || words[0] != PushLink) return null;
        for (int i = 1; i < words.Count; i++)
        {
            uint word = words[i];
            if (A64.IsBl(word)) return A64.BranchTarget(address + (ulong)(i * 4), word);
            if ((word & 0xFFC07FFF) != 0xA9007C1F && (word & 0xFFC003FF) != 0xF900001F) return null;
        }
        return null;
    }

    internal static bool IsExceptionRaise(IReadOnlyList<uint> words, ulong address, Func<ulong, string?> importName)
    {
        int saved = -1;
        bool called = false, allocated = false, stored = false;
        for (int i = 0; i < words.Count; i++)
        {
            uint word = words[i];
            if (A64.IsRet(word) || A64.IsBr(word) || A64.IsB(word) || A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsTbzTbnz(word)) return false;
            if (A64.IsBl(word))
            {
                string? name = A64.BranchTarget(address + (ulong)(i * 4), word) is { } target ? importName(target) : null;
                if (name == "__cxa_throw") return stored;
                if (saved < 0 || allocated) return false;
                if (name == "__cxa_allocate_exception")
                {
                    if (i == 0 || words[i - 1] != MoveEightToW0 || (called && saved is < 19 or > 28)) return false;
                    allocated = true;
                }
                else called = true;
                continue;
            }
            if (saved < 0)
            {
                if ((word & 0xFFFFFFE0) == 0xAA0003E0 && (word & 31) is not (0 or 31)) saved = (int)(word & 31);
                continue;
            }
            if (allocated && !stored && word == (0xF9000000 | (uint)saved)) { stored = true; continue; }
            if ((word & 31) == saved) return false;
        }
        return false;
    }

    public RuntimeRole RoleOf(ulong address) => Lookup(address)?.Role ?? RuntimeRole.None;

    private ulong ExportTarget(ulong address, int size)
    {
        if (_image.ReadAt(address, size) is not { } memory) return 0;
        for (int i = 0; i + 4 <= memory.Length; i += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(memory.Span[i..]);
            if (A64.IsB(word) || A64.IsBl(word)) return A64.BranchTarget(address + (ulong)i, word) ?? 0;
            if (A64.IsRet(word)) return 0;
        }
        return 0;
    }

    private List<uint> ReadWords(ulong address, int size)
    {
        var words = new List<uint>();
        if (_image.ReadAt(address, size) is not { } memory) return words;
        for (int i = 0; i + 4 <= memory.Length; i += 4) words.Add(BinaryPrimitives.ReadUInt32LittleEndian(memory.Span[i..]));
        return words;
    }

    internal static bool IsValueAddressStub(IReadOnlyList<uint> words) =>
        words.Count >= 2 && words[0] == AddValueOffset && A64.IsRet(words[1]);

    private const uint AddValueOffset = 0x91004000;

    private static bool IsPlainMove(uint word) => (word & 0x7FE0FFE0) == 0x2A0003E0;

    public ulong Terminal(ulong address)
    {
        for (int hops = 0; hops < 8; hops++)
        {
            if (_image.ReadAt(address, 8) is not { Length: >= 4 } memory) return address;
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(memory.Span);
            ulong pc = address;

            for (int skip = 0; skip < 3; skip++)
            {
                if (!(A64.IsBtiOrHint(word) || IsPlainMove(word))) break;
                if (_image.ReadAt(pc + 4, 4) is not { Length: 4 } nextMemory) break;
                pc += 4;
                word = BinaryPrimitives.ReadUInt32LittleEndian(nextMemory.Span);
            }
            if (!A64.IsB(word)) return address;
            var target = A64.BranchTarget(pc, word);
            if (target is null) return address;
            address = target.Value;
        }
        return address;
    }
}

public sealed class NoReturnOracle : ILiftContext
{
    private readonly BinaryImage _image;
    private readonly RuntimeRoles? _roles;
    private readonly ConcurrentDictionary<ulong, bool> _memo = new();
    private const int MaxBytes = 2048;

    private static readonly HashSet<string> NoReturnImports = new(StringComparer.Ordinal)
    {
        "abort", "__cxa_throw", "_Unwind_Resume", "__cxa_rethrow", "exit", "_exit", "__stack_chk_fail", "__assert2", "__assert",
        "__cxa_pure_virtual", "__cxa_bad_cast", "__cxa_bad_typeid", "longjmp", "siglongjmp", "pthread_exit", "__android_log_assert",
        "_ZSt9terminatev", "__cxa_call_unexpected", "__cxa_throw_bad_array_new_length", "_ZSt17__throw_bad_allocv", "quick_exit",
        "_Exit", "__fortify_fatal", "__libc_fatal", "__cxa_end_cleanup",
    };

    public NoReturnOracle(BinaryImage image, RuntimeRoles? roles = null)
    {
        _image = image;
        _roles = roles;
    }

    public bool IsFunctionStart(ulong address) => _image.FunctionAt(address) is { } function && function.Addr == address;

    public bool IsNoReturn(ulong address) => _memo.GetOrAdd(address, start => IsNoReturn(start, 0, new Dictionary<ulong, bool>()));

    private bool IsNoReturn(ulong address, int depth, Dictionary<ulong, bool> memo)
    {
        if (memo.TryGetValue(address, out bool known)) return known;
        if (depth > 10) return false;
        memo[address] = false;
        bool result = Analyze(address, depth, memo);
        memo[address] = result;
        return result;
    }

    private bool Analyze(ulong address, int depth, Dictionary<ulong, bool> memo)
    {
        if (_roles?.Lookup(address) is { Role: RuntimeRole.Throw }) return true;
        var function = _image.FunctionAt(address);
        if (function is { IsPlt: true })
            return NoReturnImports.Contains(function.Name.EndsWith("@plt", StringComparison.Ordinal) ? function.Name[..^4] : function.Name);
        foreach (var import in _image.Imports)
            if (import.PltAddr == address) return NoReturnImports.Contains(import.Name);

        ulong start = address;
        ulong size = function is not null && function.Addr == address && function.Size > 0 ? function.Size : 0;
        if (size == 0 || size > MaxBytes) return false;
        if (_image.ReadAt(start, (int)size) is not { } memory) return false;
        ulong end = start + (ulong)(memory.Length & ~3);

        var work = new Stack<ulong>();
        var seen = new HashSet<ulong>();
        work.Push(start);
        while (work.Count > 0)
        {
            ulong pc = work.Pop();
            while (true)
            {
                if (pc < start || pc >= end) return false;
                if (!seen.Add(pc)) break;
                uint word = BinaryPrimitives.ReadUInt32LittleEndian(memory.Span[(int)(pc - start)..]);
                if (A64.IsRet(word) || A64.IsBr(word)) return false;
                if ((word & 0xFFE0001F) == 0xD4200000) break;
                if (A64.IsB(word))
                {
                    ulong target = A64.BranchTarget(pc, word)!.Value;
                    if (target >= start && target < end) { pc = target; continue; }
                    if (!IsNoReturn(target, depth + 1, memo)) return false;
                    break;
                }
                if (A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsTbzTbnz(word))
                {
                    work.Push(A64.BranchTarget(pc, word)!.Value);
                    pc += 4;
                    continue;
                }
                if (A64.IsBl(word))
                {
                    ulong callTarget = A64.BranchTarget(pc, word)!.Value;
                    if (IsNoReturn(callTarget, depth + 1, memo)) break;
                }
                pc += 4;
            }
        }
        return seen.Count > 0;
    }
}
