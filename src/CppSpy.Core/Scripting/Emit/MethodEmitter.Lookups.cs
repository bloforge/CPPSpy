using System.Text;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private void EmitLookup(RuntimeLookup lookup)
    {
        var data = _options.Data ?? throw new EmitException("runtime lookups need a data area");
        ulong cache = data.Add(new byte[8], 8);
        var texts = lookup.Texts.Select(text => data.Add(Encoding.UTF8.GetBytes(text + "\0"), 1)).ToList();
        int done = _code.NewLabel();
        _code.PageAddress("x9", cache);
        _code.PageLoad("x0", "x9", cache);
        _code.Branch("cbnz x0, ", done);
        foreach (var step in lookup.Steps)
        {
            for (int j = 1; j < step.Arguments.Count; j++)
            {
                if (step.Arguments[j].Kind == RuntimeLookupArgumentKind.Previous) _code.Emit($"mov x{j}, x0");
            }
            for (int j = 0; j < step.Arguments.Count; j++)
            {
                var argument = step.Arguments[j];
                switch (argument.Kind)
                {
                    case RuntimeLookupArgumentKind.Previous:
                        break;
                    case RuntimeLookupArgumentKind.Text:
                        _code.PageAddress($"x{j}", texts[argument.Value]);
                        _code.PageOffset($"x{j}", texts[argument.Value]);
                        break;
                    case RuntimeLookupArgumentKind.Pointer:
                        _code.PageAddress($"x{j}", argument.Address);
                        _code.PageOffset($"x{j}", argument.Address);
                        break;
                    default:
                        MoveConstant(j, true, unchecked((ulong)(long)argument.Value));
                        break;
                }
            }
            CallHelper(step.Helper);
        }
        if (lookup.MethodToken != 0) EmitMethodSearch(lookup.MethodToken, data);
        _code.PageAddress("x9", cache);
        _code.PageOffset("x9", cache);
        _code.Emit("str x0, [x9, #0]");
        _code.Bind(done);
    }

    private void EmitMethodSearch(uint token, IScriptDataArea data)
    {
        ulong cell = data.Add(new byte[24], 8);
        int loop = _code.NewLabel();
        int end = _code.NewLabel();
        _code.PageAddress("x9", cell);
        _code.PageOffset("x9", cell);
        _code.Emit("str xzr, [x9, #0]");
        _code.Emit("str x0, [x9, #8]");
        _code.Bind(loop);
        _code.PageAddress("x9", cell);
        _code.PageOffset("x9", cell);
        _code.Emit("ldr x0, [x9, #8]");
        _code.Emit("mov x1, x9");
        CallHelper(ScriptRuntimeHelper.ClassGetMethods);
        _code.PageAddress("x9", cell);
        _code.PageOffset("x9", cell);
        _code.Emit("str x0, [x9, #16]");
        _code.Branch("cbz x0, ", end);
        CallHelper(ScriptRuntimeHelper.MethodGetToken);
        MoveConstant(1, false, token);
        _code.Emit("cmp w0, w1");
        _code.Branch("b.ne ", loop);
        _code.PageAddress("x9", cell);
        _code.PageOffset("x9", cell);
        _code.Emit("ldr x0, [x9, #16]");
        _code.Bind(end);
    }

    private Value StashMethodInfo(MethodSymbol method)
    {
        var slot = _runtime.MethodInfoSlot(method.MethodIndex);
        if (slot.IsOk)
        {
            _code.PageAddress("x9", slot.Value);
            _code.PageLoad("x0", "x9", slot.Value);
            return Stash(Pointer);
        }
        if (_options.Data is null) throw new EmitException(slot.Error!);
        EmitLookup(Require(_runtime.PlanMethodLookup(method.MethodIndex)));
        return Stash(Pointer);
    }

    private int StashLookedUpInfo(MethodSymbol method)
    {
        if (_options.Data is null || _runtime.MethodInfoSlot(method.MethodIndex).IsOk) return -1;
        var plan = _runtime.PlanMethodLookup(method.MethodIndex);
        if (!plan.IsOk) throw new EmitException($"method info slot not found for {method.Name}: {plan.Error}");
        EmitLookup(plan.Value!);
        return Stash(Pointer).Slot;
    }

    private int StashDispatchInfo(MethodSymbol method, Value receiver)
    {
        var info = StashMethodInfo(method);
        LoadSlot(receiver.Slot, Pointer, 0);
        NonNull(0);
        LoadSlot(info.Slot, Pointer, 1);
        _frame.Release(info.Slot);
        CallHelper(ScriptRuntimeHelper.ObjectGetVirtualMethod);
        return Stash(Pointer).Slot;
    }
}
