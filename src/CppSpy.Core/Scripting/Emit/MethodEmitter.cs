using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Scripting.Emit;

internal sealed partial class MethodEmitter
{
    private const int ThisKey = -1;
    private static readonly Scalar Pointer = new(8, false, false);

    private readonly BoundMethod _method;
    private readonly IScriptRuntime _runtime;
    private readonly EmitOptions _options;
    private readonly FrameLayout _frame;
    private readonly CodeBuffer _code = new();
    private readonly Dictionary<int, int> _breakLabels = [];
    private readonly Dictionary<int, int> _continueLabels = [];
    private readonly int _epilogue;
    private readonly Dictionary<string, int> _throwLabels = [];
    private readonly IReadOnlyList<ulong> _initialize;
    private readonly List<ulong> _slots = [];
    private int _requiredOutgoing;

    public MethodEmitter(BoundMethod method, IScriptRuntime runtime, EmitOptions options, int outgoingBytes, IReadOnlyList<ulong> initialize)
    {
        _initialize = initialize;
        _method = method;
        _runtime = runtime;
        _options = options;
        _frame = new FrameLayout(outgoingBytes);
        _epilogue = _code.NewLabel();
    }

    public EmitPass Generate()
    {
        var types = new List<ArgumentType>();
        if (!_method.IsStatic) types.Add(new ArgumentType(Pointer));
        types.AddRange(_method.Parameters.Select(ParameterType));
        types.Add(new ArgumentType(Pointer));
        var locations = ArgumentLayout.Assign(types);

        if (ReturnsIndirect) _code.Emit($"str x8, [sp, #{_frame.Offset(_frame.Variable(ReturnPointerKey))}]");
        int next = 0;
        if (!_method.IsStatic) StoreArgument(locations[next++], _frame.Variable(ThisKey));
        foreach (var parameter in _method.Parameters)
        {
            var location = locations[next++];
            if (IsStruct(parameter.Type) && !parameter.ByRef) StoreStructArgument(location, parameter);
            else StoreArgument(location, _frame.Variable(parameter.Id));
        }

        InitializeSlots();
        EmitBlock(_method.Body);
        if (_method.Body.Statements.LastOrDefault() is not BoundReturn) _code.Branch("b ", _epilogue);

        int size = _frame.Size;
        if (size > _options.MaxFrameBytes || size > 4095) throw new EmitException($"frame of {size} bytes is too large");
        _code.Bind(_epilogue);
        _code.Emit($"ldr x29, [sp, #{size - 16}]");
        _code.Emit($"ldr x30, [sp, #{size - 8}]");
        _code.Emit($"add sp, sp, #{size}");
        _code.Emit("ret");
        foreach (var (exception, label) in _throwLabels)
        {
            EmitThrowStub(label, exception);
        }

        var prologue = new[]
        {
            Asm.Word($"sub sp, sp, #{size}", 0),
            Asm.Word($"str x29, [sp, #{size - 16}]", 1),
            Asm.Word($"str x30, [sp, #{size - 8}]", 2),
            Asm.Word($"add x29, sp, #{size - 16}", 3),
        };
        var body = _code.Finish();
        var words = prologue.Concat(body).ToArray();
        var fixups = _code.Fixups.Select(fixup => fixup with { WordIndex = fixup.WordIndex + prologue.Length }).ToArray();
        return new EmitPass(words, fixups, size, _requiredOutgoing, _slots);
    }

    private void InitializeSlots()
    {
        if (_initialize.Count == 0 || _runtime.MetadataInitializer is not { } initializer) return;
        int ready = _code.NewLabel();
        ulong? flag = _options.Data?.Add(new byte[8], 8);
        if (flag is { } done)
        {
            _code.PageAddress("x9", done);
            _code.PageLoad("x9", "x9", done);
            _code.Branch("cbnz x9, ", ready);
        }
        foreach (ulong slot in _initialize)
        {
            _code.PageAddress("x0", slot);
            _code.PageOffset("x0", slot);
            _code.Call(FixupKind.Call, initializer);
        }
        if (flag is { } set)
        {
            _code.PageAddress("x9", set);
            _code.PageOffset("x9", set);
            MoveConstant(10, true, 1);
            _code.Emit("str x10, [x9, #0]");
        }
        _code.Bind(ready);
    }

    private void LoadSlotValue(string destination, string page, ulong slot)
    {
        if (!_slots.Contains(slot)) _slots.Add(slot);
        _code.PageAddress(page, slot);
        _code.PageLoad(destination, page, slot);
    }

    private void StoreArgument(ArgumentLocation location, int slot)
    {
        if (!location.Stack)
        {
            if (!location.Type.IsFloat) NormalizeInteger(location.Type, location.Index);
            StoreSlot(slot, location.Type, location.Index);
            return;
        }
        _code.Emit($"ldr x9, [x29, #{16 + location.Index * 8}]");
        _code.Emit($"str x9, [sp, #{_frame.Offset(slot)}]");
    }

    private void EmitBlock(BoundBlock block)
    {
        foreach (var statement in block.Statements) EmitStatement(statement);
    }

    private void EmitStatement(BoundStatement statement)
    {
        switch (statement)
        {
            case BoundBlock block:
                EmitBlock(block);
                break;
            case BoundExpressionStatement expression:
                EmitExpression(expression.Expression);
                break;
            case BoundLocalDeclaration declaration:
                EmitLocalDeclaration(declaration);
                break;
            case BoundIf branch:
                EmitIf(branch);
                break;
            case BoundWhile loop:
                EmitWhile(loop);
                break;
            case BoundDoWhile loop:
                EmitDoWhile(loop);
                break;
            case BoundFor loop:
                EmitFor(loop);
                break;
            case BoundBreak jump:
                _code.Branch("b ", _breakLabels[jump.TargetId]);
                break;
            case BoundContinue jump:
                _code.Branch("b ", _continueLabels[jump.TargetId]);
                break;
            case BoundReturn returned:
                EmitReturn(returned);
                break;
            case BoundThrow thrown:
                EmitThrow(thrown);
                break;
            case BoundSwitch switcher:
                EmitSwitch(switcher);
                break;
            case BoundTry:
                throw new EmitException("try, catch and finally are not supported: an exception cannot unwind through compiled code yet");
            default:
                throw new EmitException($"statement {statement.GetType().Name} is not supported yet");
        }
    }

    private void EmitLocalDeclaration(BoundLocalDeclaration declaration)
    {
        if (IsStruct(declaration.Variable.Type))
        {
            EmitStructLocal(declaration);
            return;
        }
        int slot = _frame.Variable(declaration.Variable.Id);
        if (declaration.Initializer is null)
        {
            _code.Emit($"str xzr, [sp, #{_frame.Offset(slot)}]");
            return;
        }
        EmitExpression(declaration.Initializer);
        StoreSlot(slot, Scalar.Of(declaration.Variable.Type), 0);
    }

    private void EmitIf(BoundIf branch)
    {
        int otherwise = _code.NewLabel();
        EmitCondition(branch.Condition, otherwise);
        EmitStatement(branch.Then);
        if (branch.Else is null)
        {
            _code.Bind(otherwise);
            return;
        }
        int end = _code.NewLabel();
        _code.Branch("b ", end);
        _code.Bind(otherwise);
        EmitStatement(branch.Else);
        _code.Bind(end);
    }

    private void EmitWhile(BoundWhile loop)
    {
        int top = _code.NewLabel(), end = _code.NewLabel();
        _breakLabels[loop.Id] = end;
        _continueLabels[loop.Id] = top;
        _code.Bind(top);
        EmitCondition(loop.Condition, end);
        EmitStatement(loop.Body);
        _code.Branch("b ", top);
        _code.Bind(end);
    }

    private void EmitDoWhile(BoundDoWhile loop)
    {
        int top = _code.NewLabel(), again = _code.NewLabel(), end = _code.NewLabel();
        _breakLabels[loop.Id] = end;
        _continueLabels[loop.Id] = again;
        _code.Bind(top);
        EmitStatement(loop.Body);
        _code.Bind(again);
        EmitExpression(loop.Condition);
        _code.Branch("cbnz w0, ", top);
        _code.Bind(end);
    }

    private void EmitFor(BoundFor loop)
    {
        foreach (var initializer in loop.Initializers) EmitStatement(initializer);
        int top = _code.NewLabel(), next = _code.NewLabel(), end = _code.NewLabel();
        _breakLabels[loop.Id] = end;
        _continueLabels[loop.Id] = next;
        _code.Bind(top);
        if (loop.Condition is not null) EmitCondition(loop.Condition, end);
        EmitStatement(loop.Body);
        _code.Bind(next);
        foreach (var iterator in loop.Iterators) EmitExpression(iterator);
        _code.Branch("b ", top);
        _code.Bind(end);
    }

    private void EmitCondition(BoundExpression condition, int whenFalse)
    {
        EmitExpression(condition);
        _code.Branch("cbz w0, ", whenFalse);
    }

    private void EmitReturn(BoundReturn returned)
    {
        if (returned.Value is not null && IsStruct(returned.Value.Type)) EmitStructReturn(returned.Value);
        else if (returned.Value is not null) EmitExpression(returned.Value);
        _code.Branch("b ", _epilogue);
    }

    private void EmitThrow(BoundThrow thrown)
    {
        if (thrown.Exception is null) throw new EmitException("rethrow is not supported in compiled code yet");
        EmitExpression(thrown.Exception);
        CallHelper(ScriptRuntimeHelper.RaiseException);
    }

    private void EmitSwitch(BoundSwitch switcher)
    {
        var type = Scalar.Of(switcher.Value.Type);
        if (type.IsFloat) throw new EmitException("switch on a floating point value is not supported");
        EmitExpression(switcher.Value);
        int value = _frame.Temp();
        StoreSlot(value, type, 0);
        int end = _code.NewLabel();
        _breakLabels[switcher.Id] = end;
        var sectionLabels = switcher.Sections.Select(_ => _code.NewLabel()).ToList();
        int defaultLabel = end;
        for (int i = 0; i < switcher.Sections.Count; i++)
        {
            var section = switcher.Sections[i];
            if (section.IsDefault) defaultLabel = sectionLabels[i];
            foreach (var label in section.Labels)
            {
                LoadSlot(value, type, 0);
                MoveConstant(1, type.Wide, unchecked((ulong)Convert.ToInt64(label.Value)));
                _code.Emit($"cmp {Asm.Reg(0, type.Wide)}, {Asm.Reg(1, type.Wide)}");
                _code.Branch("b.eq ", sectionLabels[i]);
            }
        }
        _code.Branch("b ", defaultLabel);
        for (int i = 0; i < switcher.Sections.Count; i++)
        {
            _code.Bind(sectionLabels[i]);
            foreach (var statement in switcher.Sections[i].Statements) EmitStatement(statement);
        }
        _code.Bind(end);
        _frame.Release(value);
    }

    private int ThrowLabel(string exception)
    {
        if (!_throwLabels.TryGetValue(exception, out int label))
        {
            label = _code.NewLabel();
            _throwLabels[exception] = label;
        }
        return label;
    }

    private void EmitThrowStub(int label, string exception)
    {
        string message = exception switch
        {
            "NullReferenceException" => "object reference not set to an instance of an object",
            "IndexOutOfRangeException" => "index was outside the bounds of the array",
            "DivideByZeroException" => "attempted to divide by zero",
            "OverflowException" => "negating the minimum value of a twos complement number is invalid",
            _ => "unable to cast object",
        };
        int exceptionName = _code.NewLabel(), exceptionMessage = _code.NewLabel(), text = _code.NewLabel();
        _code.Bind(label);
        CallHelper(ScriptRuntimeHelper.GetCorlib);
        _code.Adr("x1", exceptionName);
        _code.Adr("x2", exceptionMessage);
        _code.Adr("x3", text);
        CallHelper(ScriptRuntimeHelper.ExceptionFromNameMessage);
        CallHelper(ScriptRuntimeHelper.RaiseException);
        _code.Bind(exceptionName);
        _code.Data(System.Text.Encoding.ASCII.GetBytes("System\0"));
        _code.Bind(exceptionMessage);
        _code.Data(System.Text.Encoding.ASCII.GetBytes(exception + "\0"));
        _code.Bind(text);
        _code.Data(System.Text.Encoding.ASCII.GetBytes(message + "\0"));
    }

    private void CallHelper(ScriptRuntimeHelper helper) => _code.Call(FixupKind.Call, Require(_runtime.RuntimeHelper(helper)));

    private void NullCheck(int register)
    {
        if (_options.NullChecks) NonNull(register);
    }

    private void NonNull(int register) => _code.Branch($"cbz x{register}, ", ThrowLabel("NullReferenceException"));

    private static T Require<T>(Result<T> result) => result.IsOk ? result.Value! : throw new EmitException(result.Error!);

    private void StoreSlot(int slot, Scalar type, int register)
    {
        string target = type.IsFloat ? Asm.Fp(register, type.Size == 4) : Asm.Reg(register, true);
        _code.Emit($"str {target}, [sp, #{_frame.Offset(slot)}]");
    }

    private void LoadSlot(int slot, Scalar type, int register)
    {
        string target = type.IsFloat ? Asm.Fp(register, type.Size == 4) : Asm.Reg(register, true);
        _code.Emit($"ldr {target}, [sp, #{_frame.Offset(slot)}]");
    }
}
