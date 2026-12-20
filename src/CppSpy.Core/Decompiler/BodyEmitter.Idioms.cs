using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    internal Func<int, (LoweringContext Context, List<Node> Nodes)?>? Lambdas { get; set; }

    private IdiomLookup Idioms(List<Node> body) => new()
    {
        IsMovable = variable => Movable(variable, body),
        ListField = fieldIndex => IsListType(_p.Index.FieldOwner(fieldIndex)) ? RawFieldName(fieldIndex) : null,
        ListMethod = call => CalleeOf(call) is { } index && IsListType(_p.Methods[index].TypeIndex) ? _p.Methods[index].Name : null,
        ListCall = (fieldIndex, name, args) => Sibling(_p.Index.FieldOwner(fieldIndex), name, args.Count - 1) is { } sibling ? new CallExpr(new ManagedTarget(sibling), args) : null,
        IsArrayClear = call => CalleeOf(call) is { } index && _p.Methods[index] is { Name: "Clear", IsStatic: true } method && _m.IsSystemType(method.TypeIndex, "Array") && _m.Sig(index).Params.Length == 3,
        IsReference = variable => TypeOfVar(variable).Kind == CsKind.Ref,
        IsLambdaCache = fieldIndex => IsClosureField(fieldIndex, cache: true),
        IsLambdaSingleton = fieldIndex => IsClosureField(fieldIndex, cache: false),
        IsSetter = call => CalleeOf(call) is { } index && _p.Methods[index] is { IsStatic: false } method && method.Name.StartsWith("set_", StringComparison.Ordinal) && _m.Sig(index).Params.Length == 1,
    };

    private bool Movable(Var variable, List<Node> body)
    {
        if (_ctx.Locals.Find(candidate => candidate.Var == variable) is not { } local) return true;
        bool touched = false;
        foreach (var list in NodeTree.Lists(body))
            foreach (var node in list)
                foreach (var expression in NodeTree.Expressions(node))
                    ExprUtil.Visit(expression, part => { if (part is StackAddr address && address.Offset < local.Offset + local.Size && local.Offset < address.Offset + 16) touched = true; });
        return !touched;
    }

    private static int? CalleeOf(CallExpr call) => call.Target switch
    {
        ManagedTarget managed => managed.MethodIndex,
        VirtualTarget virtualTarget => virtualTarget.MethodIndex,
        _ => null,
    };

    private string RawFieldName(int fieldIndex) =>
        fieldIndex >= 0 && fieldIndex < _p.Meta.Fields.Length ? _p.Meta.GetString(_p.Meta.Fields[fieldIndex].NameIndex) : "";

    private bool IsListType(int typeDef) =>
        typeDef >= 0 && typeDef < _p.Types.Length && _p.Types[typeDef] is { Namespace: "System.Collections.Generic", RawName: "List`1" };

    private bool IsClosureField(int fieldIndex, bool cache)
    {
        int owner = _p.Index.FieldOwner(fieldIndex);
        if (owner < 0 || owner >= _p.Types.Length) return false;
        string ownerName = _p.Types[owner].RawName;
        string name = RawFieldName(fieldIndex);
        if (ownerName == "<>O") return cache && name.StartsWith('<');
        if (!ownerName.StartsWith("<>c", StringComparison.Ordinal)) return false;
        return cache ? name.StartsWith("<>9__", StringComparison.Ordinal) : name == "<>9";
    }

    private int? Sibling(int typeDef, string name, int parameterCount)
    {
        if (typeDef < 0 || typeDef >= _p.Meta.Types.Length) return null;
        var definition = _p.Meta.Types[typeDef];
        int? found = null;
        for (int index = definition.MethodStart; index < definition.MethodStart + definition.MethodCount && index < _p.Methods.Length; index++)
        {
            if (_p.Methods[index].Name != name || _p.Methods[index].IsStatic || _m.Sig(index).Params.Length != parameterCount) continue;
            if (found is not null) return null;
            found = index;
        }
        return found;
    }

    private bool HasOverloads(int methodIndex)
    {
        string name = _p.Methods[methodIndex].Name;
        foreach (int typeDef in _m.Ancestors(_p.Methods[methodIndex].TypeIndex))
        {
            if (typeDef < 0 || typeDef >= _p.Meta.Types.Length) continue;
            var definition = _p.Meta.Types[typeDef];
            for (int index = definition.MethodStart; index < definition.MethodStart + definition.MethodCount && index < _p.Methods.Length; index++)
                if (index != methodIndex && _p.Methods[index].Name == name) return true;
        }
        return false;
    }

    private bool TryWriteListCount(FieldAccess fieldAccess)
    {
        if (_cpp || !IsListType(_p.Index.FieldOwner(fieldAccess.FieldIndex)) || RawFieldName(fieldAccess.FieldIndex) != "_size") return false;
        int owner = _p.Index.FieldOwner(fieldAccess.FieldIndex);
        var definition = _p.Meta.Types[owner];
        for (int index = definition.MethodStart; index < definition.MethodStart + definition.MethodCount && index < _p.Methods.Length; index++)
        {
            if (_p.Methods[index].Name != "get_Count") continue;
            WriteExpr(fieldAccess.Object, PrecPrimary);
            _sb.Write(".");
            _sb.Ref("Count", RefKind.Method, index);
            return true;
        }
        return false;
    }

    private void WriteAssigned(Expr value, CsType type)
    {
        if (!_cpp && StripWidth(Simplify.Fold(value)) is NewValue { Args: [var inner] } created && NullableArgument(created.Type) is { } underlying)
        {
            WriteCoerced(inner, underlying);
            return;
        }
        WriteCoerced(value, type);
    }

    private CsType? NullableArgument(CsType type)
    {
        if (type.Ref is not { TypeDef: >= 0 } typeRef || typeRef.Args is not [var argument]) return null;
        if (_p.Types[typeRef.TypeDef] is not { Namespace: "System", RawName: "Nullable`1" }) return null;
        return _m.ToCs(argument);
    }

    private void WriteObjectInit(ObjectInit init)
    {
        if (init.Created is not NewWithCtor created) { WriteExpr(init.Created, PrecPrimary); return; }
        _sb.Write("new ");
        WriteTypeIndex(created.TypeIndex);
        if (created.Args.Count > 0)
        {
            _sb.Write("(");
            WriteArgsTyped(created.Args, _m.Sig(created.MethodIndex), 0);
            _sb.Write(")");
        }
        _sb.Write(" { ");
        for (int i = 0; i < init.Members.Count; i++)
        {
            if (i > 0) _sb.Write(", ");
            var member = init.Members[i];
            if (member.FieldIndex >= 0)
            {
                _inStore = true;
                string name = Identifier(PropertyForBackingField(member.FieldIndex) ?? FieldName(member.FieldIndex));
                _inStore = false;
                _sb.Ref(name, RefKind.Field, member.FieldIndex);
                _sb.Write(" = ");
                WriteAssigned(member.Value, TypeOf(new FieldAccess(init.Created, member.FieldIndex, 8)));
            }
            else
            {
                _sb.Ref(Identifier(_p.Methods[member.SetterIndex].Name[4..]), RefKind.Method, member.SetterIndex);
                _sb.Write(" = ");
                WriteAssigned(member.Value, _m.ToCs(_m.Sig(member.SetterIndex).Params[0].Type));
            }
        }
        _sb.Write(" }");
    }

    private bool TryWriteDelegateArgument(Expr argument)
    {
        if (_cpp || argument is not NewWithCtor { Args: [var target, MethodInfoOf methodInfo] } created) return false;
        if (_p.TypeTable.Get(created.TypeIndex) is not { TypeDef: >= 0 } delegateType || !IsDelegateDef(delegateType.TypeDef)) return false;
        string name = Identifier(_p.Names.Method(methodInfo.MethodIndex));
        switch (target)
        {
            case VarRef { Var.Name: "this" }:
                if (_names.Values.Contains(name)) _sb.Write("this.");
                _sb.Ref(name, RefKind.Method, methodInfo.MethodIndex);
                return true;
            case StaticFieldAccess singleton when IsClosureField(singleton.FieldIndex, cache: false):
                if (TryWriteLambda(methodInfo.MethodIndex)) return true;
                WriteExpr(target, PrecPrimary);
                _sb.Write(".");
                _sb.Ref(name, RefKind.Method, methodInfo.MethodIndex);
                return true;
            case Const { Value: 0 } or NullConst:
                WriteTypeRef(_m.ClassType(_p.Methods[methodInfo.MethodIndex].TypeIndex).Ref!);
                _sb.Write(".");
                _sb.Ref(name, RefKind.Method, methodInfo.MethodIndex);
                return true;
            default:
                if (ExprUtil.HasCall(target)) return false;
                WriteExpr(target, PrecPrimary);
                _sb.Write(".");
                _sb.Ref(name, RefKind.Method, methodInfo.MethodIndex);
                return true;
        }
    }

    private bool TryWriteLambda(int methodIndex)
    {
        if (Lambdas?.Invoke(methodIndex) is not { } source) return false;
        var nested = new BodyEmitter(source.Context, _w, _sb);
        var own = source.Nodes.Where(node => node is not DeclNode).ToList();
        var nodes = ExpressionIdioms.Run(own, nested.Idioms(own));
        if (LambdaResult(nodes) is not { } result) return false;
        var parameters = source.Context.ParamVars.Where(parameter => parameter.Name != "this").ToList();
        bool ownOnly = true;
        ExprUtil.Visit(result, expression =>
        {
            if (expression is VarRef { Var: var used } && !parameters.Contains(used)) ownOnly = false;
            if (expression is Load or StackAddr or AddrOf or Undef or Intrinsic or CallExpr { Target: DirectTarget or IndirectTarget or NativeTarget }) ownOnly = false;
        });
        if (!ownOnly || parameters.Count != source.Context.Sig.Params.Length) return false;
        var names = new List<string>();
        for (int i = 0; i < parameters.Count; i++)
        {
            string baseName = Identifier(parameters[i].Name ?? "arg");
            if (_used.Contains(baseName) || names.Contains(baseName)) baseName = nested.SuggestName(parameters[i]);
            string name = baseName;
            for (int k = 2; _used.Contains(name) || names.Contains(name); k++) name = baseName + k;
            names.Add(name);
            nested._names[parameters[i]] = name;
            nested._used.Add(name);
        }
        _sb.Write(names.Count == 1 ? names[0] : "(" + string.Join(", ", names) + ")");
        _sb.Write(" => ");
        if (source.Context.Sig.Return.Code == Et.Void) nested.WriteExpr(result, 0);
        else nested.WriteCoerced(result, _m.ToCs(source.Context.Sig.Return));
        return true;
    }

    private Expr? LambdaResult(List<Node> nodes)
    {
        if (nodes.Count > 0 && nodes[^1] is ReturnNode { Value: null }) nodes = nodes.Take(nodes.Count - 1).ToList();
        return nodes switch
        {
            [StmtNode { Stmt: ExprStmt { Value: CallExpr call } }] when !IsAccessorCall(call) => call,
            [ReturnNode { Value: { } returned }] => returned,
            _ => null,
        };
    }

    private bool IsAccessorCall(CallExpr call) =>
        CalleeOf(call) is not { } index || _p.Methods[index].Name.StartsWith("set_", StringComparison.Ordinal)
        || _p.Methods[index].Name.StartsWith("add_", StringComparison.Ordinal) || _p.Methods[index].Name.StartsWith("remove_", StringComparison.Ordinal)
        || _p.Methods[index].Name == ".ctor";

    private List<Expr> WithoutDefaults(List<Expr> args, int methodIndex, MethodSig signature)
    {
        if (_cpp || HasOverloads(methodIndex)) return args;
        var method = _p.Methods[methodIndex];
        int count = args.Count;
        while (count > 0 && count <= signature.Params.Length && IsDefaultArgument(args[count - 1], method.Def.ParameterStart + count - 1, signature.Params[count - 1])) count--;
        return count == args.Count ? args : args.Take(count).ToList();
    }

    private bool IsDefaultArgument(Expr argument, int parameterIndex, ParamSig parameter)
    {
        if (parameter.ByRef || parameterIndex < 0 || parameterIndex >= _p.Meta.Parameters.Length) return false;
        if ((_p.ParamAttrs(parameterIndex) & 0x1000) == 0 || !_constants.TryParamDefault(parameterIndex, out var stored)) return false;
        var type = _m.ToCs(parameter.Type);
        object? value = _constants.Read(parameter.Type, stored.DataIndex);
        argument = StripWidth(Simplify.Fold(argument));
        return value switch
        {
            null => type.Kind == CsKind.Ref && argument is NullConst or Const { Value: 0 },
            bool flag => argument is Const flagConstant && (flagConstant.Value != 0) == flag,
            string text => argument is StringLit literal && literal.Value == text,
            float single => argument is FConst singleConstant && (float)singleConstant.Value == single,
            double number => argument is FConst doubleConstant && doubleConstant.Value == number,
            char character => SameBits(argument, character, type),
            sbyte or byte or short or ushort or int or uint or long => SameBits(argument, Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture), type),
            ulong unsigned => SameBits(argument, unchecked((long)unsigned), type),
            _ => false,
        };
    }

    private static bool SameBits(Expr argument, long expected, CsType type)
    {
        if (argument is not Const constant || !type.IsInteger) return false;
        ulong mask = Simplify.MaskOf(type.Bits > 0 ? type.Bits : 64);
        return ((ulong)constant.Value & mask) == ((ulong)expected & mask);
    }
}
