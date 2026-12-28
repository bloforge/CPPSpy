using System.Globalization;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Naming;

namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private readonly LoweringContext _ctx;
    private readonly CSharpWriter? _w;
    private readonly Constants _constants;
    private readonly bool _cpp;
    private readonly bool _compileSafe;
    private readonly SourceBuilder _sb;
    private readonly Il2CppProgram _p;
    private readonly Il2CppModel _m;
    private readonly Dictionary<Var, string> _names = new();
    private bool _inStore;
    private CsType? _expected;
    private (CsType? Expected, Expr? Value) _placeholder;
    private readonly Dictionary<Var, string> _original = new();
    private readonly HashSet<string> _used = new();
    private readonly HashSet<Var> _declared = new();
    private readonly HashSet<Assign> _declaresHere = new();
    private readonly Dictionary<Block, string> _labels = new();

    private static readonly IReadOnlyDictionary<string, string> EmptyRenames = new Dictionary<string, string>();
    private readonly IReadOnlyDictionary<string, string> _renames;
    private readonly bool _renameParameters;

    public BodyEmitter(LoweringContext context, CSharpWriter? writer, SourceBuilder builder, bool cpp = false, IReadOnlyDictionary<string, string>? renames = null, bool renameParameters = false)
    {
        _renames = renames ?? EmptyRenames;
        _renameParameters = renameParameters;
        _ctx = context;
        _w = writer;
        _cpp = cpp;
        _compileSafe = !cpp && writer is { CompileSafe: true };
        _constants = writer?.Constants ?? new Constants(context.P);
        _sb = builder;
        _p = context.P;
        _m = context.Model;
    }

    private static void StripDecls(List<Node> nodes)
    {
        nodes.RemoveAll(n => n is DeclNode);
        foreach (var node in nodes)
        {
            switch (node)
            {
                case IfNode ifNode: StripDecls(ifNode.Then); if (ifNode.Else is not null) StripDecls(ifNode.Else); break;
                case WhileNode whileNode: StripDecls(whileNode.Body); break;
                case ForEachNode forEachNode: StripDecls(forEachNode.Body); break;
                case DoWhileNode doWhileNode: StripDecls(doWhileNode.Body); break;
                case ForNode forNode: StripDecls(forNode.Init); StripDecls(forNode.Step); StripDecls(forNode.Body); break;
                case SwitchNode switchNode: foreach (var switchCase in switchNode.Cases) StripDecls(switchCase.Body); if (switchNode.Default is not null) StripDecls(switchNode.Default); break;
                case TryNode tryNode: StripDecls(tryNode.Body); StripDecls(tryNode.Handler); break;
            }
        }
    }

    private int? InfixPrecedence(CallExpr callExpr)
    {
        int methodIndex = callExpr.Target is ManagedTarget managedTarget ? managedTarget.MethodIndex : ((VirtualTarget)callExpr.Target).MethodIndex;
        var method = _p.Methods[methodIndex];
        if (!method.IsStatic) return null;
        if (!_cpp && IsStringConcat(methodIndex, callExpr.Args.Count)) return PrecAdd;
        return BinaryOperator(method.Name) switch
        {
            "==" or "!=" => PrecEq,
            "<" or ">" or "<=" or ">=" => PrecRel,
            "*" or "/" or "%" => PrecMul,
            "+" or "-" => PrecAdd,
            _ => null,
        };
    }

    private void AdoptEnumSourceTypes(List<Node> body)
    {
        var sources = new Dictionary<Var, CsType>();
        var blocked = new HashSet<Var>();
        foreach (var node in NodesIn(body))
        {
            if (node is StmtNode { Stmt: var stmt })
            {
                foreach (var operand in stmt.Operands()) BlockArithmetic(operand, blocked);
                if (stmt is not Assign assign) { foreach (var defined in stmt.Defs()) blocked.Add(defined); continue; }
                if (assign.Value is Const) continue;
                if (assign.Value is not (FieldAccess or VarRef)) { blocked.Add(assign.Dst); continue; }
                var type = TypeOf(assign.Value);
                if (type.Kind != CsKind.Int || type.Ref is not { TypeDef: >= 0 } enumRef || !_p.Types[enumRef.TypeDef].IsEnum) { blocked.Add(assign.Dst); continue; }
                if (sources.TryGetValue(assign.Dst, out var known) && known.Ref!.TypeDef != enumRef.TypeDef) blocked.Add(assign.Dst);
                else sources[assign.Dst] = type;
            }
            else
            {
                foreach (var condition in ConditionsOf(node)) BlockArithmetic(condition, blocked);
            }
        }
        foreach (var (variable, type) in sources)
            if (!blocked.Contains(variable) && TypeOfVar(variable).Kind == CsKind.Int) _ctx.Types[variable] = type;
    }

    private static void BlockArithmetic(Expr root, HashSet<Var> blocked) => ExprUtil.Visit(root, expression =>
    {
        if (expression is Bin binary)
        {
            if (StripWidth(binary.A) is VarRef { Var: var left }) blocked.Add(left);
            if (StripWidth(binary.B) is VarRef { Var: var right }) blocked.Add(right);
        }
        else if (expression is Cmp compare)
        {
            if (StripWidth(compare.A) is VarRef { Var: var a } && StripWidth(compare.B) is Const { Value: not 0 }) blocked.Add(a);
            if (StripWidth(compare.B) is VarRef { Var: var b } && StripWidth(compare.A) is Const { Value: not 0 }) blocked.Add(b);
        }
    });

    private static IEnumerable<Expr> ConditionsOf(Node node)
    {
        switch (node)
        {
            case IfNode ifNode: yield return ifNode.Cond; break;
            case WhileNode { Cond: not null } whileNode: yield return whileNode.Cond; break;
            case DoWhileNode doWhileNode: yield return doWhileNode.Cond; break;
            case ForNode forNode when forNode.Cond is not null: yield return forNode.Cond; break;
            case SwitchNode switchNode: yield return switchNode.Value; break;
            case ReturnNode { Value: not null } returnNode: yield return returnNode.Value; break;
        }
    }

    private static IEnumerable<Node> NodesIn(List<Node> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            switch (node)
            {
                case IfNode ifNode:
                    foreach (var inner in NodesIn(ifNode.Then)) yield return inner;
                    if (ifNode.Else is not null) foreach (var inner in NodesIn(ifNode.Else)) yield return inner;
                    break;
                case WhileNode whileNode: foreach (var inner in NodesIn(whileNode.Body)) yield return inner; break;
                case ForEachNode forEachNode: foreach (var inner in NodesIn(forEachNode.Body)) yield return inner; break;
                case DoWhileNode doWhileNode: foreach (var inner in NodesIn(doWhileNode.Body)) yield return inner; break;
                case ForNode forNode:
                    foreach (var inner in NodesIn(forNode.Init)) yield return inner;
                    foreach (var inner in NodesIn(forNode.Step)) yield return inner;
                    foreach (var inner in NodesIn(forNode.Body)) yield return inner;
                    break;
                case SwitchNode switchNode:
                    foreach (var switchCase in switchNode.Cases) foreach (var inner in NodesIn(switchCase.Body)) yield return inner;
                    if (switchNode.Default is not null) foreach (var inner in NodesIn(switchNode.Default)) yield return inner;
                    break;
                case TryNode tryNode:
                    foreach (var inner in NodesIn(tryNode.Body)) yield return inner;
                    foreach (var inner in NodesIn(tryNode.Handler)) yield return inner;
                    break;
            }
        }
    }

    public void WriteBody(List<Node> body)
    {
        _operatorLookup = InfixPrecedence;
        StripDecls(body);
        CountedLoops.Fold(body, TypeOf);
        if (!_cpp) DelegateAssignments.Fold(body, DelegateCall);
        if (!_cpp) body = ExpressionIdioms.Run(body, Idioms(body));
        ShortCircuits.Fold(body);
        if (!_cpp) StateResumes.Fold(body);
        if (!_cpp) IfElseTernaries.Fold(body);
        if (!_cpp) SwitchChains.Fold(body, IsStringEquality);
        AdoptEnumSourceTypes(body);
        TrailingReturns.Fold(body);
        for (int i = 0; i < _ctx.ParamVars.Count; i++)
        {
            var parameterVar = _ctx.ParamVars[i];
            string parameterName = _cpp && parameterVar.Name == "this" ? "__this" : parameterVar.Name!;
            if (ParameterOriginal(i) is { } original)
            {
                _original[parameterVar] = original;
                if (_renameParameters && _renames.TryGetValue(original, out var renamed) && _used.Add(renamed)) parameterName = renamed;
            }
            _names[parameterVar] = parameterName;
            _used.Add(parameterName);
            _declared.Add(parameterVar);
        }
        NameVariables(body);
        PlaceDeclarations(body);
        _sb.Line("{");
        _sb.Indent();
        foreach (var note in _ctx.Fn.Notes.Concat(_ctx.Notes).Distinct()) _sb.Line("// " + note);
        WriteNodes(body);
        _sb.Unindent();
        _sb.Line("}");
    }

    private string? ParameterOriginal(int index)
    {
        if (_ctx.IsNative) return null;
        int first = _ctx.Sig.IsStatic ? 0 : 1;
        if (index < first || index - first >= _ctx.Sig.Params.Length) return null;
        return _ctx.Sig.Params[index - first].Name;
    }

    private void WriteVariable(Var variable)
    {
        string name = _names[variable];
        if (!_original.TryGetValue(variable, out var original)) { _sb.Write(name); return; }
        _sb.Ref(name, RefKind.Variable, _ctx.IsNative ? -1 : _ctx.Method.Index, original);
    }

    private void NameVariables(List<Node> body)
    {
        var vars = new List<Var>();
        void Collect(IEnumerable<Node> nodes)
        {
            foreach (var node in nodes)
            {
                switch (node)
                {
                    case StmtNode stmtNode:
                        foreach (var definedVar in stmtNode.Stmt.Defs()) if (!vars.Contains(definedVar)) vars.Add(definedVar);
                        foreach (var operand in stmtNode.Stmt.Operands()) CollectExpr(operand, vars);
                        break;
                    case IfNode ifNode: CollectExpr(ifNode.Cond, vars); Collect(ifNode.Then); if (ifNode.Else is not null) Collect(ifNode.Else); break;
                    case WhileNode whileNode: if (whileNode.Cond is not null) CollectExpr(whileNode.Cond, vars); Collect(whileNode.Body); break;
                    case ForEachNode forEachNode: if (!vars.Contains(forEachNode.Item)) vars.Add(forEachNode.Item); CollectExpr(forEachNode.Collection, vars); Collect(forEachNode.Body); break;
                    case DoWhileNode doWhileNode: CollectExpr(doWhileNode.Cond, vars); Collect(doWhileNode.Body); break;
                    case ForNode forNode: Collect(forNode.Init); CollectExpr(forNode.Cond, vars); Collect(forNode.Step); Collect(forNode.Body); break;
                    case SwitchNode switchNode: CollectExpr(switchNode.Value, vars); foreach (var switchCase in switchNode.Cases) Collect(switchCase.Body); if (switchNode.Default is not null) Collect(switchNode.Default); break;
                    case TryNode tryNode: Collect(tryNode.Body); Collect(tryNode.Handler); break;
                    case ReturnNode returnNode when returnNode.Value is not null: CollectExpr(returnNode.Value, vars); break;
                    case ThrowNode throwNode: CollectExpr(throwNode.Value, vars); break;
                }
            }
        }
        Collect(body);
        var argumentNames = ArgumentNames(body);
        var members = ImplicitMemberNames(body);

        foreach (var variable in vars)
        {
            if (_names.ContainsKey(variable)) continue;
            string baseName = SuggestName(variable, argumentNames);
            string name = baseName;
            for (int i = 2; members.Contains(name) || !_used.Add(name); i++) name = baseName + i;
            _original[variable] = name;
            if (_renames.TryGetValue(name, out var renamed) && _used.Add(renamed)) name = renamed;
            _names[variable] = name;
        }
    }

    private static void CollectExpr(Expr expression, List<Var> vars)
    {
        ExprUtil.Visit(expression, node => { if (node is VarRef varRef && !vars.Contains(varRef.Var)) vars.Add(varRef.Var); });
    }

    private string SuggestName(Var variable, IReadOnlyDictionary<Var, string>? argumentNames = null)
    {
        if (variable.Name == CountedLoops.IndexName) return CountedLoops.IndexName;
        Expr? definition = variable.Def is Assign assign ? assign.Value : null;
        string? hint = definition switch
        {
            FieldAccess fieldAccess => FieldHint(fieldAccess.FieldIndex),
            StaticFieldAccess staticField => FieldHint(staticField.FieldIndex),
            CallExpr { Target: ManagedTarget managedTarget } => MethodHint(managedTarget.MethodIndex),
            CallExpr { Target: VirtualTarget virtualTarget } => MethodHint(virtualTarget.MethodIndex),
            NewWithCtor newWithCtor => TypeHint(newWithCtor.TypeIndex),
            NewObject newObject => TypeHint(newObject.TypeIndex),
            NewArray => "array",
            StringLit => "text",
            ArrayElem => ClassName(variable) ?? "item",
            ArrayLength or StringLength => "length",
            BoxOf => "obj",
            _ => null,
        };
        if (hint is null && argumentNames is not null && argumentNames.TryGetValue(variable, out var argumentName)) hint = argumentName;
        if (hint is null)
        {
            var csType = _ctx.Types.TryGetValue(variable, out var mappedType) ? mappedType : variable.Type;
            hint = csType.Kind switch
            {
                CsKind.Bool => "flag",
                CsKind.Int => "num",
                CsKind.Float or CsKind.Double => "num",
                CsKind.Ref when csType.Name == "string" => "text",
                CsKind.Ref or CsKind.Struct => csType.Ref is { TypeDef: >= 0 } typeRef ? FieldNameSuggester.CamelCase(_p.Names.Type(typeRef.TypeDef)) ?? "obj" : "obj",
                _ => variable.Class == RegClass.Float ? "num" : "val",
            };
        }
        return Il2CppLowering.Sanitize(hint);
    }

    private Dictionary<Var, string> ArgumentNames(List<Node> body)
    {
        var names = new Dictionary<Var, string>();
        foreach (var list in NodeTree.Lists(body))
            foreach (var node in list)
                foreach (var expression in NodeTree.Expressions(node))
                    ExprUtil.Visit(expression, part => AddArgumentName(part, names));
        return names;
    }

    private void AddArgumentName(Expr expression, Dictionary<Var, string> names)
    {
        if (expression is not CallExpr call || CalleeOf(call) is not { } methodIndex) return;
        var signature = _m.Sig(methodIndex);
        int first = signature.IsStatic ? 0 : 1;
        for (int k = first; k < call.Args.Count && k - first < signature.Params.Length; k++)
        {
            var parameter = signature.Params[k - first];
            if (!parameter.ByRef || call.Args[k] is not AddrOf { Inner: VarRef { Var: var target } } || names.ContainsKey(target)) continue;
            if (parameter.Name.StartsWith("param_", StringComparison.Ordinal)) continue;
            names[target] = LowerFirst(parameter.Name);
        }
    }

    private HashSet<string> ImplicitMemberNames(List<Node> body)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var list in NodeTree.Lists(body))
            foreach (var node in list)
                foreach (var expression in NodeTree.Expressions(node))
                    ExprUtil.Visit(expression, part => AddAccessorName(part, names));
        return names;
    }

    private void AddAccessorName(Expr expression, HashSet<string> names)
    {
        if (expression is not CallExpr { Target: ManagedTarget or VirtualTarget, Args: [VarRef { Var.Name: "this" }, ..] } call || CalleeOf(call) is not { } methodIndex) return;
        string methodName = _p.Names.Method(methodIndex);
        if (methodName.StartsWith("get_", StringComparison.Ordinal) || methodName.StartsWith("set_", StringComparison.Ordinal)) names.Add(methodName[4..]);
    }

    private string? ClassName(Var variable)
    {
        var csType = TypeOfVar(variable);
        return csType.Kind is CsKind.Ref or CsKind.Struct && csType.TypeDef >= 0 ? FieldNameSuggester.CamelCase(_p.Names.Type(csType.TypeDef)) : null;
    }

    private string? FieldHint(int fieldIndex)
    {
        if (fieldIndex < 0 || fieldIndex >= _p.Meta.Fields.Length) return null;
        return Tidy(_p.FieldDisplayName(fieldIndex));
    }

    private string? MethodHint(int methodIndex) => MethodNameHint(_p.Names.Method(methodIndex));

    internal static string? MethodNameHint(string name)
    {
        if (name.StartsWith("op_", StringComparison.Ordinal)) return null;
        if (name.StartsWith("Internal_", StringComparison.Ordinal)) name = name[9..];
        if (name.StartsWith("get_", StringComparison.Ordinal)) name = name[4..];
        else if (name.StartsWith("Get", StringComparison.Ordinal) && name.Length > 3) name = name[3..];
        else if (name.StartsWith("Create", StringComparison.Ordinal) && name.Length > 6) name = name[6..];
        else if (name.StartsWith("Find", StringComparison.Ordinal) && name.Length > 4) name = name[4..];
        else if (name is ".ctor" or ".cctor") return null;
        return name.Length == 0 ? null : Tidy(name);
    }

    private string? TypeHint(int typeIndex)
    {
        var typeRef = _p.TypeTable.Get(typeIndex);
        return typeRef.TypeDef >= 0 ? FieldNameSuggester.CamelCase(_p.Names.Type(typeRef.TypeDef)) : null;
    }

    private static string Tidy(string name)
    {
        name = name.TrimStart('_');
        if (name.StartsWith("m_", StringComparison.Ordinal)) name = name[2..];
        int angleIndex = name.IndexOf('<');
        if (angleIndex == 0) { int closeIndex = name.IndexOf('>'); name = closeIndex > 1 ? name[1..closeIndex] : "value"; }
        return LowerFirst(name.Length == 0 ? "value" : name);
    }

    private static string LowerFirst(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private sealed class DeclNode(Var variable) : Node { public Var Var { get; } = variable; }

    private void PlaceDeclarations(List<Node> root)
    {
        var refs = new Dictionary<Var, List<List<(List<Node> List, int Index)>>>();
        var firstAssign = new Dictionary<Var, (Assign Stmt, List<Node> List, int Index)>();
        var stack = new List<(List<Node> List, int Index)>();
        var loopOwned = new HashSet<Var>();
        foreach (var forNode in NodesIn(root).OfType<ForNode>())
        {
            if (forNode.Init is not [StmtNode { Stmt: Assign init }] || _declared.Contains(init.Dst) || Occurrences(root, init.Dst) != Occurrences([forNode], init.Dst)) continue;
            loopOwned.Add(init.Dst);
            _declaresHere.Add(init);
        }

        void Note(Var trackedVar, bool isDef, Stmt? statement)
        {
            if (_declared.Contains(trackedVar) || loopOwned.Contains(trackedVar)) return;
            if (!refs.TryGetValue(trackedVar, out var occurrences)) refs[trackedVar] = occurrences = new();
            occurrences.Add(new List<(List<Node>, int)>(stack));
            if (isDef && statement is Assign assign && !firstAssign.ContainsKey(trackedVar)) firstAssign[trackedVar] = (assign, stack[^1].List, stack[^1].Index);
        }

        void NoteExpr(Expr expression) => ExprUtil.Visit(expression, node => { if (node is VarRef varRef) Note(varRef.Var, false, null); });

        void Walk(List<Node> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                stack.Add((list, i));
                switch (list[i])
                {
                    case StmtNode stmtNode:
                        foreach (var operand in stmtNode.Stmt.Operands()) NoteExpr(operand);
                        foreach (var definedVar in stmtNode.Stmt.Defs()) Note(definedVar, true, stmtNode.Stmt);
                        break;
                    case IfNode ifNode: NoteExpr(ifNode.Cond); Walk(ifNode.Then); if (ifNode.Else is not null) Walk(ifNode.Else); break;
                    case WhileNode whileNode: if (whileNode.Cond is not null) NoteExpr(whileNode.Cond); Walk(whileNode.Body); break;
                    case ForEachNode forEachNode: _declared.Add(forEachNode.Item); NoteExpr(forEachNode.Collection); Walk(forEachNode.Body); break;
                    case DoWhileNode doWhileNode: Walk(doWhileNode.Body); NoteExpr(doWhileNode.Cond); break;
                    case ForNode forNode: Walk(forNode.Init); NoteExpr(forNode.Cond); Walk(forNode.Step); Walk(forNode.Body); break;
                    case SwitchNode switchNode: NoteExpr(switchNode.Value); foreach (var switchCase in switchNode.Cases) Walk(switchCase.Body); if (switchNode.Default is not null) Walk(switchNode.Default); break;
                    case TryNode tryNode: Walk(tryNode.Body); Walk(tryNode.Handler); break;
                    case ReturnNode returnNode when returnNode.Value is not null: NoteExpr(returnNode.Value); break;
                    case ThrowNode throwNode: NoteExpr(throwNode.Value); break;
                }
                stack.RemoveAt(stack.Count - 1);
            }
        }
        Walk(root);

        var inserts = new List<(List<Node> List, int Index, Var Var)>();
        foreach (var (variable, paths) in refs)
        {
            var common = new List<(List<Node> List, int Index)>(paths[0]);
            foreach (var path in paths.Skip(1))
            {
                int k = 0;
                while (k < common.Count && k < path.Count && ReferenceEquals(common[k].List, path[k].List) && (k < common.Count - 1 && k < path.Count - 1 ? common[k].Index == path[k].Index : true)) k++;
                common.RemoveRange(k, common.Count - k);
            }
            if (common.Count == 0) common.Add((root, 0));
            var (lca, _) = common[^1];

            int first = int.MaxValue;
            foreach (var visitedPath in paths)
            {
                int position = visitedPath.FindIndex(x => ReferenceEquals(x.List, lca));
                if (position >= 0) first = Math.Min(first, visitedPath[position].Index);
            }
            if (first == int.MaxValue) first = 0;

            if (firstAssign.TryGetValue(variable, out var firstAssignment) && ReferenceEquals(firstAssignment.List, lca) && firstAssignment.Index == first)
                _declaresHere.Add(firstAssignment.Stmt);
            else inserts.Add((lca, first, variable));
        }
        foreach (var group in inserts.GroupBy(i => i.List))
            foreach (var insert in group.OrderByDescending(i => i.Index).ThenBy(i => _names.GetValueOrDefault(i.Var)))
                group.Key.Insert(insert.Index, new DeclNode(insert.Var));
    }

    private static int Occurrences(List<Node> nodes, Var variable)
    {
        int found = 0;
        void Visit(Expr expression) => ExprUtil.Visit(expression, node => { if (node is VarRef { Var: var used } && used == variable) found++; });
        foreach (var node in NodesIn(nodes))
        {
            if (node is StmtNode { Stmt: var statement })
            {
                foreach (var operand in statement.Operands()) Visit(operand);
                found += statement.Defs().Count(defined => defined == variable);
            }
            foreach (var condition in ConditionsOf(node)) Visit(condition);
            if (node is ForEachNode forEachNode) { Visit(forEachNode.Collection); if (forEachNode.Item == variable) found++; }
            if (node is ThrowNode throwNode) Visit(throwNode.Value);
        }
        return found;
    }

    private void WriteNodes(List<Node> nodes)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            if (!_cpp && nodes[i] is TryNode tryNode && TryShape.TrailingCopy(tryNode, nodes, i + 1) is var copy and > 0)
            {
                _sb.Line("try");
                WriteBlock(tryNode.Body);
                _sb.Line("finally");
                WriteBlock(TryShape.FinallyBody(tryNode));
                i += copy;
                continue;
            }
            WriteNode(nodes[i]);
        }
    }

    private void WriteBlock(List<Node> nodes)
    {
        _sb.Line("{");
        _sb.Indent();
        WriteNodes(nodes);
        _sb.Unindent();
        _sb.Line("}");
    }

    private string LabelName(Block block) => _labels.TryGetValue(block, out var name) ? name : _labels[block] = $"IL_{block.Addr:X}";

    private void WriteNode(Node node)
    {
        switch (node)
        {
            case DeclNode declNode:
                WriteVarType(declNode.Var);
                _sb.Write(" "); WriteVariable(declNode.Var); _sb.Line(";");
                _declared.Add(declNode.Var);
                break;
            case StmtNode stmtNode: WriteStmt(stmtNode.Stmt); break;
            case IfNode ifNode:
                _sb.Write("if (");
                WriteCondition(ifNode.Cond);
                _sb.Line(")");
                WriteBlock(ifNode.Then);
                if (ifNode.Else is { Count: > 0 })
                {
                    if (ifNode.Else.Count == 1 && ifNode.Else[0] is IfNode inner)
                    {
                        _sb.Write("else ");
                        WriteNode(inner);
                    }
                    else { _sb.Line("else"); WriteBlock(ifNode.Else); }
                }
                break;
            case ForEachNode forEachNode:
                if (_cpp) { _sb.Write("for (auto "); WriteVariable(forEachNode.Item); _sb.Write(" : "); WriteExpr(forEachNode.Collection, 0); _sb.Line(")"); }
                else { _sb.Write("foreach ("); WriteVarType(forEachNode.Item); _sb.Write(" "); WriteVariable(forEachNode.Item); _sb.Write(" in "); WriteExpr(forEachNode.Collection, 0); _sb.Line(")"); }
                WriteBlock(forEachNode.Body);
                break;
            case WhileNode whileNode:
                _sb.Write("while (");
                if (whileNode.Cond is null) _sb.Write("true"); else WriteCondition(whileNode.Cond);
                _sb.Line(")");
                WriteBlock(whileNode.Body);
                break;
            case DoWhileNode doWhileNode:
                _sb.Line("do");
                WriteBlock(doWhileNode.Body);
                _sb.Write("while (");
                WriteCondition(doWhileNode.Cond);
                _sb.Line(");");
                break;
            case ForNode forNode:
                _sb.Write("for (");
                WriteInline(forNode.Init);
                _sb.Write("; ");
                WriteCondition(forNode.Cond);
                _sb.Write("; ");
                WriteInline(forNode.Step);
                _sb.Line(")");
                WriteBlock(forNode.Body);
                break;
            case SwitchNode switchNode: WriteSwitch(switchNode); break;
            case TryNode tryNode:
                _sb.Line("try");
                WriteBlock(tryNode.Body);
                if (_cpp) _sb.Line(tryNode.Kind == HandlerKind.Catch ? $"catch (Il2CppExceptionWrapper& {Lifter.ExceptionName})" : "catch (...)");
                else if (tryNode.CatchType >= 0) { WriteTypedCatch(tryNode); break; }
                else _sb.Line("catch");
                WriteBlock(tryNode.Handler);
                break;
            case RethrowNode: _sb.Line("throw;"); break;
            case BreakNode: _sb.Line("break;"); break;
            case ContinueNode: _sb.Line("continue;"); break;
            case ReturnNode returnNode:
                if (returnNode.Value is null) _sb.Line("return;");
                else { _sb.Write("return "); WriteCoerced(returnNode.Value, _m.ToCs(_ctx.Sig.Return)); _sb.Line(";"); }
                break;
            case ThrowNode throwNode:
                if (_cpp) { _sb.Write("IL2CPP_RAISE_MANAGED_EXCEPTION("); WriteExpr(throwNode.Value, 0); _sb.Line(", NULL);"); }
                else { _sb.Write("throw "); WriteExpr(throwNode.Value, 0); _sb.Line(";"); }
                break;
            case GotoNode gotoNode: _sb.Line($"goto {LabelName(gotoNode.Target)};"); break;
            case LabelNode labelNode: _sb.Unindent(); _sb.Line($"{LabelName(labelNode.Target)}:" + (_compileSafe ? " ;" : "")); _sb.Indent(); break;
            case CommentNode commentNode: _sb.Line("// " + commentNode.Text); break;
        }
    }

    private void WriteInline(List<Node> nodes)
    {
        bool first = true;
        foreach (var node in nodes)
        {
            if (node is not StmtNode { Stmt: Assign assign }) continue;
            if (!first) _sb.Write(", ");
            first = false;
            if (!_declaresHere.Contains(assign) && _declared.Contains(assign.Dst) && TryWriteCompound(assign, asStatement: false)) continue;
            if (_declaresHere.Contains(assign) && _declared.Add(assign.Dst)) { WriteVarType(assign.Dst); _sb.Write(" "); }
            WriteVariable(assign.Dst); _sb.Write(" = ");
            WriteCoerced(assign.Value, TypeOfVar(assign.Dst), DeclaredType(assign.Dst));
        }
    }

    private void WriteSwitch(SwitchNode switchNode)
    {
        Expr value = switchNode.Value;
        long shift = 0;
        if (value is Bin { Op: BinOp.Sub, B: Const constant } subtract) { value = subtract.A; shift = constant.Value; }
        else if (value is Bin { Op: BinOp.Add, B: Const addConstant } addition) { value = addition.A; shift = -addConstant.Value; }
        _sb.Write("switch (");
        WriteExpr(value, 0);
        _sb.Line(")");
        _sb.Line("{");
        _sb.Indent();
        foreach (var switchCase in switchNode.Cases)
        {
            foreach (var caseValue in switchCase.Values) _sb.Line($"case {caseValue + shift}:");
            foreach (var caseText in switchCase.Texts) _sb.Line($"case \"{Constants.EscapeString(caseText)}\":");
            _sb.Indent();
            WriteNodes(switchCase.Body);
            _sb.Unindent();
        }
        if (switchNode.Default is not null)
        {
            _sb.Line("default:");
            _sb.Indent();
            WriteNodes(switchNode.Default);
            _sb.Unindent();
        }
        _sb.Unindent();
        _sb.Line("}");
    }

    private bool TryWriteCompound(Assign assign, bool asStatement)
    {
        if (!TypeOfVar(assign.Dst).IsInteger || TypeOfVar(assign.Dst).Kind == CsKind.Bool) return false;
        if (StripWidth(assign.Value) is not Bin { Op: BinOp.Add or BinOp.Sub, B: Const constant } binary || StripWidth(binary.A) is not VarRef varRef || varRef.Var != assign.Dst) return false;
        long step = constant.Value;
        if (binary.Op == BinOp.Sub) step = -step;
        if (step == 1) { WriteVariable(assign.Dst); _sb.Write("++"); }
        else if (step == -1) { WriteVariable(assign.Dst); _sb.Write("--"); }
        else if (step > 0) { WriteVariable(assign.Dst); _sb.Write($" += {step}"); }
        else { WriteVariable(assign.Dst); _sb.Write($" -= {-step}"); }
        if (asStatement) _sb.Line(";");
        return true;
    }

    private void WriteStmt(Stmt statement)
    {
        switch (statement)
        {
            case Assign assign:
                {
                    if (assign.Value is Undef) return;
                    if (!_declaresHere.Contains(assign) && _declared.Contains(assign.Dst) && (TryWriteCompound(assign, asStatement: true) || !_cpp && TryWriteCompoundAssign(assign))) return;
                    var type = TypeOfVar(assign.Dst);
                    if (_declaresHere.Contains(assign) && _declared.Add(assign.Dst)) { WriteVarType(assign.Dst); _sb.Write(" "); }
                    WriteVariable(assign.Dst); _sb.Write(" = ");
                    WriteCoerced(assign.Value, type, DeclaredType(assign.Dst));
                    _sb.Line(";");
                    break;
                }
            case StoreStmt storeStmt:
                _inStore = true;
                WriteStore(storeStmt);
                _inStore = false;
                break;
            case DelegateAssign delegateAssign:
                WriteExpr(delegateAssign.Target, 15);
                _sb.Write(delegateAssign.Add ? " += " : " -= ");
                WriteHandler(delegateAssign.Handler);
                _sb.Line(";");
                break;
            case ExprStmt exprStmt:
                if (IsImplicitBaseCall(exprStmt.Value)) break;
                if (TryWriteAccessorStatement(exprStmt.Value)) break;
                if (_compileSafe && !IsCallStatement(exprStmt.Value))
                {
                    _sb.Write("_ = ");
                    WriteExpr(exprStmt.Value, 0);
                    _sb.Line(";");
                    break;
                }
                WriteExpr(exprStmt.Value, 0);
                _sb.Line(";");
                break;
            case AsmStmt asmStmt:
                if (!_compileSafe) _sb.Line("/* asm: " + asmStmt.Text.Replace("*/", "* /") + " */");
                else WriteUnsupportedStatement("inline assembly: " + asmStmt.Text);
                break;
            case CallStmt callStmt:
                if (!_compileSafe) _sb.Line($"/* unresolved call to {IrPrinter.Target(callStmt.Target)} */");
                else WriteUnsupportedStatement("unresolved call: " + IrPrinter.Target(callStmt.Target));
                break;
        }
    }

    private void WriteStore(StoreStmt storeStmt)
    {
        if (storeStmt.IsLValue)
        {
            if (!_cpp && TryWriteCompoundStore(storeStmt)) return;
            if (TryWritePackStore(storeStmt)) return;
            if (!_cpp && storeStmt.Address is FieldAccess targetField) WriteFieldAccess(targetField, target: true);
            else WriteExpr(storeStmt.Address, 15);
            _sb.Write(" = ");
            WriteAssigned(storeStmt.Value, TypeOf(storeStmt.Address));
            _sb.Line(";");
            return;
        }
        if (_compileSafe)
        {
            WriteUnsupportedStatement($"raw memory store ({storeStmt.Bytes} bytes)");
            return;
        }
        string type = storeStmt.IsFloat ? (storeStmt.Bytes == 8 ? "double" : "float") : storeStmt.Bytes switch { 1 => "byte", 2 => "ushort", 4 => "int", _ => "long" };
        _sb.Write($"*({type}*)(");
        WriteExpr(storeStmt.Address, 0);
        _sb.Write(") = ");
        WriteExpr(storeStmt.Value, 2);
        _sb.Line(";");
    }

    private bool? DelegateCall(CallExpr call)
    {
        if (call.Target is not ManagedTarget target || _p.Methods[target.MethodIndex] is not { Name: "Combine" or "Remove" } method) return null;
        return _m.IsSystemType(method.TypeIndex, "Delegate") ? method.Name == "Combine" : null;
    }

    private void WriteHandler(Expr handler)
    {
        if (!_cpp && handler is NewWithCtor { Args: [VarRef { Var.Name: "this" }, MethodInfoOf methodInfoOf] } created
            && _p.TypeTable.Get(created.TypeIndex) is { TypeDef: >= 0 } delegateType && IsDelegateDef(delegateType.TypeDef))
        {
            string name = Identifier(_p.Names.Method(methodInfoOf.MethodIndex));
            if (!_names.Values.Contains(name))
            {
                _sb.Ref(name, RefKind.Method, methodInfoOf.MethodIndex);
                return;
            }
        }
        WriteExpr(handler, 2);
    }

    private bool IsImplicitBaseCall(Expr expression) =>
        expression is CallExpr { Target: ManagedTarget target, Args.Count: 1 } call && StripAddress(call.Args[0]) is VarRef { Var.Name: "this" }
        && _p.Methods[target.MethodIndex] is var callee
        && ImplicitBaseCall.Matches(callee.Name, callee.TypeIndex, _ctx.Sig.DeclaringType, _ctx.Sig.IsCtor, 1);

    private bool TryWriteAccessorStatement(Expr expression)
    {
        if (_cpp) return false;
        if (expression is not CallExpr { Target: ManagedTarget or VirtualTarget } callExpr) return false;
        int methodIndex = callExpr.Target is ManagedTarget managedTarget ? managedTarget.MethodIndex : ((VirtualTarget)callExpr.Target).MethodIndex;
        var method = _p.Methods[methodIndex];
        var signature = _m.Sig(methodIndex);
        if (IndexerAccessors.IsSetter(method.Name, signature.Params.Length, callExpr.Args.Count))
        {
            WriteExpr(StripAddress(callExpr.Args[0]), PrecPrimary);
            _sb.Write("[");
            WriteCoerced(callExpr.Args[1], _m.ToCs(signature.Params[0].Type));
            _sb.Write("] = ");
            WriteCoerced(callExpr.Args[2], _m.ToCs(signature.Params[1].Type));
            _sb.Line(";");
            return true;
        }
        if (method.Name.StartsWith("set_", StringComparison.Ordinal) && signature.Params.Length == 1 && callExpr.Args.Count == (signature.IsStatic ? 1 : 2))
        {
            WriteMemberTarget(callExpr, signature, methodIndex, method.Name[4..]);
            _sb.Write(" = ");
            WriteCoerced(callExpr.Args[^1], _m.ToCs(signature.Params[0].Type));
            _sb.Line(";");
            return true;
        }
        if ((method.Name.StartsWith("add_", StringComparison.Ordinal) || method.Name.StartsWith("remove_", StringComparison.Ordinal)) && signature.Params.Length == 1 && callExpr.Args.Count == (signature.IsStatic ? 1 : 2))
        {
            bool isAdd = method.Name.StartsWith("add_", StringComparison.Ordinal);
            WriteMemberTarget(callExpr, signature, methodIndex, method.Name[(isAdd ? 4 : 7)..]);
            _sb.Write(isAdd ? " += " : " -= ");
            WriteHandler(callExpr.Args[^1]);
            _sb.Line(";");
            return true;
        }
        return false;
    }

    private void WriteMemberTarget(CallExpr callExpr, MethodSig signature, int methodIndex, string member)
    {
        string name = Identifier(member);
        if (signature.IsStatic) { WriteTypeRef(_m.ClassType(signature.DeclaringType).Ref!); _sb.Write("."); }
        else
        {
            var receiver = StripAddress(callExpr.Args[0]);
            if (!OmitsThis(receiver, name)) { WriteExpr(receiver, 15); _sb.Write("."); }
        }
        _sb.Ref(name, RefKind.Method, methodIndex);
    }

    private CsType TypeOfVar(Var variable) => _ctx.Types.TryGetValue(variable, out var knownType) && knownType.IsKnown ? knownType : variable.Type;

    private CsType TypeOf(Expr expression) => Il2CppLowering.TypeOf(_ctx, expression);

    private void WriteVarType(Var variable)
    {
        var type = TypeOfVar(variable);
        if (type.IsKnown) { WriteType(type); return; }

        if (variable.Class == RegClass.Float) { _sb.Write(variable.Bits == 64 ? "double" : "float"); return; }
        _sb.Write(variable.Def is Assign { Value: var assignedValue } && assignedValue.Bits == 32 ? "int" : "long");
    }

    private CsType DeclaredType(Var variable)
    {
        var type = TypeOfVar(variable);
        if (type.IsKnown) return type;
        if (variable.Class == RegClass.Float) return variable.Bits == 64 ? CsType.Double : CsType.Single;
        return variable.Def is Assign { Value: var assignedValue } && assignedValue.Bits == 32 ? CsType.Int32 : CsType.Int64;
    }

    private void WriteTypeRef(TypeRef typeRef)
    {
        if (_cpp) CppNames.WriteType(_sb, _p, typeRef);
        else _w!.WriteTypeRef(typeRef);
    }

    private void WriteType(CsType csType)
    {
        if (_cpp) { WriteCppCsType(csType); return; }
        if (csType.Ref is { } typeRef && csType.Kind != CsKind.Pointer) { WriteTypeRef(new TypeRef { Code = typeRef.Code, TypeDef = typeRef.TypeDef, Args = typeRef.Args, Element = typeRef.Element, Rank = typeRef.Rank, GenericParam = typeRef.GenericParam }); return; }
        if (csType.Kind == CsKind.Pointer && csType.Ref is { } pointerTypeRef) { WriteTypeRef(new TypeRef { Code = pointerTypeRef.Code, TypeDef = pointerTypeRef.TypeDef, Args = pointerTypeRef.Args, Element = pointerTypeRef.Element, Rank = pointerTypeRef.Rank }); return; }
        _sb.Write(csType.Name.Length > 0 ? csType.Name : "var");
    }

    private void WriteCppCsType(CsType csType)
    {
        if (csType.Ref is { } typeRef) { CppNames.WriteType(_sb, _p, typeRef); return; }
        _sb.Write(csType.Kind switch
        {
            CsKind.Bool => "bool",
            CsKind.Float => "float",
            CsKind.Double => "double",
            CsKind.Void => "void",
            CsKind.Int => csType.Bits switch { 8 => csType.Signed ? "int8_t" : "uint8_t", 16 => csType.Signed ? "int16_t" : "uint16_t", 32 => csType.Signed ? "int32_t" : "uint32_t", _ => csType.Signed ? "int64_t" : "uint64_t" },
            CsKind.Ref when csType.Name == "string" => "String_t*",
            CsKind.Ref => "RuntimeObject*",
            _ => "intptr_t",
        });
    }

    private void WriteCondition(Expr expression) => WriteExpr(Boolify(expression), 0);

    private Expr Boolify(Expr expression)
    {
        expression = Simplify.Fold(expression);
        switch (expression)
        {
            case Cmp { Cc: Cc.Ne or Cc.Eq, B: Const { Value: 0 } } compare:
                {
                    var inner = StripWidth(compare.A);
                    if (inner is Bin { Op: BinOp.And, B: Const { Value: 1 } } andBinary && TypeOf(StripWidth(andBinary.A)).Kind == CsKind.Bool) inner = StripWidth(andBinary.A);
                    var csType = TypeOf(inner);
                    if (csType.Kind == CsKind.Bool) return compare.Cc == Cc.Ne ? inner : new BoolNot(inner);
                    if (csType.Kind == CsKind.Ref) return new Cmp(compare.Cc, inner, new NullConst(), 64);
                    if (inner is Select { IfTrue: Const { Value: 1 }, IfFalse: Const { Value: 0 } } selectExpr) return compare.Cc == Cc.Ne ? Boolify(selectExpr.Cond) : new BoolNot(Boolify(selectExpr.Cond));
                    return compare;
                }
            case Cmp { A: var operand, B: Const { Value: 0 } } compareToNull when TypeOf(operand).Kind == CsKind.Ref:
                return new Cmp(compareToNull.Cc, operand, new NullConst(), 64);
            case BoolNot boolNot: return Simplify.Fold(new BoolNot(Boolify(boolNot.A)));
            case BoolAnd boolAnd: return new BoolAnd(Boolify(boolAnd.A), Boolify(boolAnd.B));
            case BoolOr boolOr: return new BoolOr(Boolify(boolOr.A), Boolify(boolOr.B));
            case Select select: return new Select(Boolify(select.Cond), select.IfTrue, select.IfFalse);
            case Bin { Op: BinOp.Xor, B: Const { Value: 1 } } toggle when TypeOf(StripWidth(toggle.A)).Kind == CsKind.Bool:
                return Simplify.Fold(new BoolNot(StripWidth(toggle.A)));
            case Bin { Op: BinOp.Or or BinOp.And or BinOp.Xor } or Ext or Trunc when StripWidth(expression) is Bin { Op: BinOp.Or or BinOp.And or BinOp.Xor } && BoolOperand(expression, IsBoolTyped) is { } logicalBool:
                return logicalBool;
            case Ext or Trunc or Bin { Op: BinOp.And, B: Const { Value: 1 } }:
                {
                    var inner = StripWidth(expression is Bin binary ? binary.A : expression);
                    if (TypeOf(inner).Kind == CsKind.Bool) return inner;
                    return expression;
                }
        }
        return expression;
    }

    private bool IsBoolTyped(Expr expression) => TypeOf(expression).Kind == CsKind.Bool;

    internal static Expr? BoolOperand(Expr expression, Func<Expr, bool> isBool)
    {
        var inner = StripWidth(expression);
        return inner switch
        {
            Select { IfTrue: Const { Value: 1 }, IfFalse: Const { Value: 0 } } select when IsBoolShaped(select.Cond, isBool) => select.Cond,
            Select { IfTrue: Const { Value: 0 }, IfFalse: Const { Value: 1 } } select when IsBoolShaped(select.Cond, isBool) => new BoolNot(select.Cond),
            Bin { Op: BinOp.Xor, B: Const { Value: 1 } } toggle when BoolOperand(toggle.A, isBool) is { } toggled => new BoolNot(toggled),
            Bin { Op: BinOp.And, B: Const { Value: 1 } } masked when BoolOperand(masked.A, isBool) is { } maskedBool => maskedBool,
            Bin { Op: BinOp.Or or BinOp.And or BinOp.Xor } logical when BoolOperand(logical.A, isBool) is { } left && BoolOperand(logical.B, isBool) is { } right => new Bin(logical.Op, left, right, logical.Width),
            _ when IsBoolShaped(inner, isBool) => inner,
            _ => null,
        };
    }

    private static bool IsBoolShaped(Expr expression, Func<Expr, bool> isBool) => expression is Cmp or BoolAnd or BoolOr or BoolNot or BoolConst || isBool(expression);

    private static Expr StripWidth(Expr expression)
    {
        while (true)
        {
            if (expression is Ext extend) expression = extend.A;
            else if (expression is Trunc truncate) expression = truncate.A;
            else return expression;
        }
    }

    private void WriteCoerced(Expr expression, CsType expected, CsType? declared = null)
    {
        expression = Simplify.Fold(expression);
        if (expected.Kind == CsKind.Bool)
        {
            var boolExpr = Boolify(expression);
            if (boolExpr is Const constant) { _sb.Write(constant.Value != 0 ? "true" : "false"); return; }
            if (boolExpr is Select { IfTrue: Const { Value: 1 }, IfFalse: Const { Value: 0 } } select) { WriteExpr(Boolify(select.Cond), 0); return; }
            if (boolExpr is Select { IfTrue: Const { Value: 0 }, IfFalse: Const { Value: 1 } } negatedSelect) { WriteExpr(Simplify.Fold(new BoolNot(Boolify(negatedSelect.Cond))), 0); return; }
            if (boolExpr is Bin { Op: BinOp.And, B: Const { Value: 1 } } andBinary && TypeOf(StripWidth(andBinary.A)).Kind == CsKind.Bool) { WriteExpr(StripWidth(andBinary.A), 0); return; }
            _expected = expected;
            WriteExpr(boolExpr, 0);
            return;
        }
        if (expected.IsInteger && expected.Kind != CsKind.Bool && !_cpp && StripWidth(expression) is Bin { Op: BinOp.Or or BinOp.And or BinOp.Xor } && BoolOperand(expression, IsBoolTyped) is { } flag)
        {
            _sb.Write("(");
            WriteExpr(flag, PrecTernary + 1);
            _sb.Write(" ? 1 : 0)");
            return;
        }
        if (expected.Kind == CsKind.Ref && expression is Const { Value: 0 }) { _sb.Write(_cpp ? "NULL" : "null"); return; }
        if (!_cpp && expression is Pack pack && VectorConstructor(pack, expected) is { } created) { WriteExpr(created, 2); return; }
        if (!_cpp && expression is Pack zeroPack && ZeroStruct(zeroPack, expected)) { _sb.Write("default"); return; }
        if (expected.Kind == CsKind.Int && expected.Ref is { TypeDef: >= 0 } enumTypeRef && _p.Types[enumTypeRef.TypeDef].IsEnum && expression is Const enumConstant)
        {
            long raw = expected.Bits >= 64 ? enumConstant.Value : Simplify.SignExtend(enumConstant.Value, expected.Bits);
            _sb.Write(_constants.Format(enumTypeRef, ConvertToUnderlying(enumTypeRef, raw)));
            return;
        }
        if (expected.Kind == CsKind.Int && expected.Name == "char" && expression is Const charConstant) { _sb.Write(Constants.CharLiteral((char)charConstant.Value)); return; }
        if (expected.IsFloating && expression is Const bitsConstant && BitsAsFloat(bitsConstant.Value, expected.Kind == CsKind.Double) is { } bitsFloat) { _sb.Write(FormatFloat(bitsFloat)); return; }
        if (expected.IsInteger && expression is Const integerConstant)
        {
            WriteIntegerConstant(integerConstant, expected);
            return;
        }
        _expected = expected.IsKnown ? expected : declared;
        WriteExpr(expression, 2);
    }

    internal static FConst? BitsAsFloat(long bits, bool isDouble)
    {
        if (bits is >= -0xFFFF and <= 0xFFFF) return null;
        return isDouble ? new FConst(BitConverter.Int64BitsToDouble(bits), true) : new FConst(BitConverter.Int32BitsToSingle((int)bits), false);
    }

    private void WriteIntegerConstant(Const constant, CsType type)
    {
        ulong bits = (ulong)constant.Value & Simplify.MaskOf(type.Bits);
        if (type.Signed)
        {
            long value = Simplify.SignExtend((long)bits, type.Bits);
            _sb.Write(value.ToString(CultureInfo.InvariantCulture));
            if (type.Bits == 64) _sb.Write("L");
            return;
        }

        _sb.Write(bits.ToString(CultureInfo.InvariantCulture));
        _sb.Write(type.Bits == 64 ? "UL" : type.Bits == 32 ? "U" : "");
    }

    private object ConvertToUnderlying(TypeRef enumType, long value) => value;

    private const int PrecPrimary = 15, PrecUnary = 14, PrecMul = 13, PrecAdd = 12, PrecShift = 11, PrecRel = 10, PrecEq = 9, PrecAnd = 8, PrecXor = 7, PrecOr = 6, PrecCondAnd = 5, PrecCondOr = 4, PrecTernary = 3;

    private static int Prec(Expr expression) => expression switch
    {
        Const constant => constant.Value < 0 ? PrecUnary : PrecPrimary,
        FConst floatConstant => floatConstant.Value < 0 ? PrecUnary : PrecPrimary,
        Bin binary => binary.Op switch
        {
            BinOp.Mul or BinOp.SDiv or BinOp.UDiv => PrecMul,
            BinOp.Add or BinOp.Sub => PrecAdd,
            BinOp.Shl or BinOp.LShr or BinOp.AShr => PrecShift,
            BinOp.And => PrecAnd,
            BinOp.Xor => PrecXor,
            BinOp.Or => PrecOr,
            _ => PrecPrimary,
        },
        FBin floatBinary => floatBinary.Op is FOp.Mul or FOp.Div ? PrecMul : floatBinary.Op is FOp.Add or FOp.Sub ? PrecAdd : PrecPrimary,
        Cmp { Cc: Cc.Vs } nanCheck => IsSingleNaNCheck(nanCheck) ? PrecPrimary : PrecCondOr,
        Cmp compare => compare.Cc is Cc.Eq or Cc.Ne ? PrecEq : PrecRel,
        BoolAnd => PrecCondAnd,
        BoolOr => PrecCondOr,
        BoolNot { A: CallExpr { Target: ManagedTarget or VirtualTarget, Args.Count: 2 } notEqualCall } when OperatorPrecedence(notEqualCall) == PrecEq => PrecEq,
        BoolNot or Un or Ext or Trunc or FUn { Op: FOp.Neg } => PrecUnary,
        Select => PrecTernary,
        Cvt => PrecUnary,
        CallExpr { Target: ManagedTarget or VirtualTarget } callExpr when OperatorPrecedence(callExpr) is { } precedence => precedence,
        _ => PrecPrimary,
    };

    private static int? OperatorPrecedence(CallExpr callExpr)
    {
        return _operatorLookup?.Invoke(callExpr);
    }

    [ThreadStatic] private static Func<CallExpr, int?>? _operatorLookup;

    private string Identifier(string name) => _cpp ? name : CSharpIdentifier.Written(name, _compileSafe);

    private void WriteExpr(Expr expression, int minPrec)
    {
        DecompileBudget.Check();
        var expected = _expected;
        _expected = null;
        expression = Simplify.Fold(expression);
        int precedence = Prec(expression);
        bool paren = precedence < minPrec;
        if (paren) _sb.Write("(");
        var outer = _placeholder;
        _placeholder = (expected, expression);
        WriteExprCore(expression);
        _placeholder = outer;
        if (paren) _sb.Write(")");
    }

    private void WriteExprCore(Expr expression)
    {
        if (_cpp && WriteExprCpp(expression)) return;
        switch (expression)
        {
            case Const constant: WriteConst(constant); break;
            case FConst floatConstant: _sb.Write(FormatFloat(floatConstant)); break;
            case BoolConst boolConst: _sb.Write(boolConst.Value ? "true" : "false"); break;
            case NullConst: _sb.Write("null"); break;
            case Undef: _sb.Write("default"); break;
            case StringLit stringLit: _sb.Write("\"" + Constants.EscapeString(stringLit.Value) + "\""); break;
            case VarRef varRef: if (_names.ContainsKey(varRef.Var)) WriteVariable(varRef.Var); else _sb.Write(varRef.Var.ToString()); break;
            case Trunc truncate: WriteNarrow(truncate.A, truncate.Width); break;
            case Ext extend: WriteExtended(extend); break;
            case Bin binary: WriteBin(binary); break;
            case Un unary: WriteUn(unary); break;
            case FBin floatBinary: WriteFBin(floatBinary); break;
            case FUn floatUnary: WriteFUn(floatUnary); break;
            case Cvt convert: WriteCvt(convert); break;
            case Cmp compare: WriteCmp(compare); break;
            case BoolAnd boolAnd: WriteExpr(Boolify(boolAnd.A), PrecCondAnd); _sb.Write(" && "); WriteExpr(Boolify(boolAnd.B), PrecCondAnd + 1); break;
            case BoolOr boolOr: WriteExpr(Boolify(boolOr.A), PrecCondOr); _sb.Write(" || "); WriteExpr(Boolify(boolOr.B), PrecCondOr + 1); break;
            case BoolNot { A: CallExpr { Target: ManagedTarget or VirtualTarget, Args.Count: 2 } equalityCall } when OperatorPrecedence(equalityCall) == PrecEq:
                {
                    int equalityMethodIndex = equalityCall.Target is ManagedTarget equalityManagedTarget ? equalityManagedTarget.MethodIndex : ((VirtualTarget)equalityCall.Target).MethodIndex;
                    var equalitySignature = _m.Sig(equalityMethodIndex);
                    WriteCoerced(equalityCall.Args[0], _m.ToCs(equalitySignature.Params[0].Type));
                    _sb.Write(_p.Methods[equalityMethodIndex].Name == "op_Equality" ? " != " : " == ");
                    WriteCoerced(equalityCall.Args[1], _m.ToCs(equalitySignature.Params[1].Type));
                    break;
                }
            case BoolNot boolNot: _sb.Write("!"); WriteExpr(Boolify(boolNot.A), PrecUnary); break;
            case Select coalesce when !_cpp && NullCoalesce.TryMatch(coalesce, out var coalesced, out var fallback) && TypeOf(coalesced).Kind == CsKind.Ref:
                WriteNullCoalesce(coalesced, fallback);
                break;
            case Select select: WriteExpr(Boolify(select.Cond), PrecTernary + 1); _sb.Write(" ? "); WriteExpr(select.IfTrue, PrecTernary + 1); _sb.Write(" : "); WriteExpr(select.IfFalse, PrecTernary); break;
            case FieldAccess fieldAccess: WriteFieldAccess(fieldAccess); break;
            case StaticFieldAccess staticField:
                {
                    int owner = _p.Index.FieldOwner(staticField.FieldIndex);
                    string staticName = Identifier(FieldName(staticField.FieldIndex));
                    if (owner >= 0 && !OmitsOwnType(owner, staticName)) { WriteTypeRef(_m.ClassType(owner).Ref!); _sb.Write("."); }
                    _sb.Ref(staticName, RefKind.Field, staticField.FieldIndex);
                    break;
                }
            case ArrayElem arrayElem: WriteExpr(arrayElem.Array, PrecPrimary); _sb.Write("["); WriteExpr(Simplify.Fold(arrayElem.Index), 0); _sb.Write("]"); break;
            case ArrayLength arrayLength: WriteExpr(arrayLength.Array, PrecPrimary); _sb.Write(".Length"); break;
            case StringLength stringLength: WriteExpr(stringLength.Str, PrecPrimary); _sb.Write(".Length"); break;
            case StringChar stringChar: WriteExpr(stringChar.Str, PrecPrimary); _sb.Write("["); WriteExpr(Simplify.Fold(stringChar.Index), 0); _sb.Write("]"); break;
            case NewObject newObject: _sb.Write("new "); WriteTypeIndex(newObject.TypeIndex); _sb.Write("()"); break;
            case NewWithCtor newWithCtor: WriteNew(newWithCtor); break;
            case NewArray newArray: WriteNewArray(newArray); break;
            case IsInstOf isInstOf: WriteExpr(isInstOf.Obj, PrecRel + 1); _sb.Write(isInstOf.Throwing ? " /* cast to */ " : " as "); WriteTypeIndex(isInstOf.TypeIndex); break;
            case BoxOf boxOf: _sb.Write("(object)"); WriteExpr(boxOf.Value, PrecUnary); break;
            case UnboxOf unboxOf:
                if (!_compileSafe) { _sb.Write("(unbox)"); WriteExpr(unboxOf.Obj, PrecUnary); }
                else WriteUnsupportedExpression("unbox pointer");
                break;
            case UnboxValue unboxValue: _sb.Write("(" + (unboxValue.IsFloat ? (unboxValue.Bytes == 8 ? "double" : "float") : unboxValue.Bytes switch { 1 => unboxValue.Signed ? "sbyte" : "byte", 2 => unboxValue.Signed ? "short" : "ushort", 4 => unboxValue.Signed ? "int" : "uint", _ => unboxValue.Signed ? "long" : "ulong" }) + ")"); WriteExpr(unboxValue.Obj, PrecUnary); break;
            case BoxedData boxedData:
                if (!_compileSafe) { _sb.Write("unbox("); WriteExpr(boxedData.Obj, 0); _sb.Write(")"); }
                else WriteUnsupportedExpression("boxed data pointer");
                break;
            case ClassOf classOf: _sb.Write("typeof("); WriteTypeIndex(classOf.TypeIndex); _sb.Write(")"); break;
            case TypeObjOf typeObjOf: _sb.Write("typeof("); WriteTypeIndex(typeObjOf.TypeIndex); _sb.Write(")"); break;
            case MethodInfoOf methodInfoOf:
                if (!_compileSafe) { _sb.Write("/* method */ "); _sb.Ref(Identifier(_p.Names.Method(methodInfoOf.MethodIndex)), RefKind.Method, methodInfoOf.MethodIndex); }
                else WriteUnsupportedExpression("method metadata handle");
                break;
            case MethodSpecOf:
                if (!_compileSafe) _sb.Write("/* generic method */ null");
                else WriteUnsupportedExpression("generic method metadata handle");
                break;
            case FieldInfoOf:
                if (!_compileSafe) _sb.Write("/* field */ null");
                else WriteUnsupportedExpression("field metadata handle");
                break;
            case StaticBase staticBase:
                if (!_compileSafe) { WriteTypeIndex(staticBase.TypeIndex); _sb.Write(".<statics>"); }
                else WriteUnsupportedExpression("unlowered static-field base");
                break;
            case CallExpr callExpr: WriteCall(callExpr); break;
            case MakeStruct makeStruct: WriteMakeStruct(makeStruct); break;
            case ObjectInit objectInit: WriteObjectInit(objectInit); break;
            case StructPart structPart: WritePart(structPart); break;
            case InterfaceInvokeData interfaceInvoke:
                if (!_compileSafe) { _sb.Write("/* interface slot */ "); WriteExpr(interfaceInvoke.Obj, PrecPrimary); }
                else WriteUnsupportedExpression("unresolved interface invocation data");
                break;
            case AddrOf addrOf:
                if (!_compileSafe) { _sb.Write("&"); WriteExpr(addrOf.Inner, PrecUnary); }
                else WriteUnsupportedExpression("raw address-of expression");
                break;
            case NewValue newValue: _sb.Write("new "); WriteType(newValue.Type); _sb.Write("("); WriteArgsTyped(newValue.Args, _m.Sig(newValue.MethodIndex, newValue.GenericIndex >= 0 ? _ctx.Env.GenericOf(newValue.GenericIndex) : null), 0); _sb.Write(")"); break;
            case StackAddr stackAddr:
                if (!_compileSafe) _sb.Write($"&stack[{(stackAddr.Offset < 0 ? "-0x" + (-stackAddr.Offset).ToString("X") : "0x" + stackAddr.Offset.ToString("X"))}]");
                else WriteUnsupportedExpression("stack address");
                break;
            case Load load:
                if (!_compileSafe) WriteRawLoad(load);
                else WriteUnsupportedExpression($"raw memory load ({load.Bytes} bytes)");
                break;
            case Intrinsic { Name: Lifter.ExceptionName or Lifter.SelectorName } exceptionValue: _sb.Write(exceptionValue.Name); break;
            case Intrinsic intrinsic when !_cpp && MathCalls.Lookup(intrinsic.Name) is { } math: WriteMathCall(intrinsic, math.Method, math.IsDouble); break;
            case Intrinsic intrinsic: _sb.Write(intrinsic.Name + "("); WriteArgs(intrinsic.Args); _sb.Write(")"); break;
            default:
                if (!_compileSafe) _sb.Write("/* " + expression.GetType().Name + " */");
                else WriteUnsupportedExpression("unsupported expression: " + expression.GetType().Name);
                break;
        }
    }

    private void WriteUnsupportedExpression(string reason)
    {
        if (_compileSafe)
        {
            _sb.Write("global::CppSpy.Unsupported");
            WritePlaceholderTypeArgument();
            _sb.Write("(\"" + Constants.EscapeString("CPPSpy could not reconstruct " + reason) + "\")");
            return;
        }
        _sb.Write("throw new global::System.NotSupportedException(\"" + Constants.EscapeString("CPPSpy could not reconstruct " + reason) + "\")");
    }

    private void WritePlaceholderTypeArgument()
    {
        var (expected, value) = _placeholder;
        if (PlaceholderType(expected, value is null ? CsType.Unknown : TypeOf(value)) is not { } type) return;
        _sb.Write("<");
        WriteType(type);
        _sb.Write(">");
    }

    internal static CsType? PlaceholderType(CsType? expected, CsType actual)
    {
        var type = expected is { IsKnown: true } ? expected : actual;
        if (!type.IsKnown || type.Kind is CsKind.Void or CsKind.Pointer) return null;
        return type.Ref is null && type.Name.Length == 0 ? null : type;
    }

    private bool IsCallStatement(Expr value) => value switch
    {
        NewValue or NewWithCtor => true,
        CallExpr call => CalleeOf(call) is not { } index || !IsRenderedAsSugar(_p.Methods[index].Name),
        _ => false,
    };

    private static bool IsRenderedAsSugar(string name) => name.StartsWith("get_", StringComparison.Ordinal) || name.StartsWith("op_", StringComparison.Ordinal);

    private void WriteUnsupportedStatement(string reason)
    {
        _sb.Line("throw new global::System.NotSupportedException(\"" + Constants.EscapeString("CPPSpy could not reconstruct " + reason) + "\");");
    }

    private static string CppMath(FOp op, bool isDouble) => isDouble ? CppMathFloat(op)[..^1] : CppMathFloat(op);

    private static string CppMathFloat(FOp op) => op switch
    {
        FOp.Abs => "fabsf",
        FOp.Sqrt => "sqrtf",
        FOp.Floor => "floorf",
        FOp.Ceil => "ceilf",
        FOp.Trunc => "truncf",
        FOp.Max => "fmaxf",
        FOp.Min => "fminf",
        _ => "roundf",
    };

    private bool IsPointerLike(Expr expression)
    {
        if (expression is VarRef { Var: var variable } && variable.Name == "this") return true;
        var type = TypeOf(expression);
        return type.Kind is CsKind.Ref || (type.Kind == CsKind.Pointer);
    }

    private void WriteCppCall(CallExpr callExpr)
    {
        switch (callExpr.Target)
        {
            case ManagedTarget or VirtualTarget:
                {
                    int methodIndex = callExpr.Target is ManagedTarget managedTarget ? managedTarget.MethodIndex : ((VirtualTarget)callExpr.Target).MethodIndex;
                    var method = _p.Methods[methodIndex];
                    var signature = _m.Sig(methodIndex);
                    if (callExpr.Target is VirtualTarget virtualTarget)
                    {
                        WriteInvokerName(virtualTarget.Interface, signature);
                        _sb.Write("::Invoke(");
                        _sb.Write(method.Def.Slot.ToString(CultureInfo.InvariantCulture));
                        _sb.Write(" /* ");
                        _sb.Ref(_p.MethodDisplay(method), RefKind.Method, methodIndex);
                        _sb.Write(" */");
                        if (virtualTarget.Interface) { _sb.Write(", "); _sb.Ref(CppNames.TypeStruct(_p, method.TypeIndex), RefKind.Type, method.TypeIndex); _sb.Write("_il2cpp_TypeInfo_var"); }
                        foreach (var argument in callExpr.Args) { _sb.Write(", "); WriteExpr(argument, 2); }
                        _sb.Write(")");
                        return;
                    }
                    _sb.Ref(CppNames.MethodName(_p, method), RefKind.Method, methodIndex);
                    _sb.Write("(");
                    int first = signature.IsStatic ? 0 : 1;
                    for (int i = 0; i < callExpr.Args.Count; i++)
                    {
                        if (i > 0) _sb.Write(", ");
                        int parameterIndex = i - first;
                        if (parameterIndex >= 0 && parameterIndex < signature.Params.Length) WriteCoerced(callExpr.Args[i], _m.ToCs(signature.Params[parameterIndex].Type));
                        else WriteExpr(callExpr.Args[i], 2);
                    }
                    _sb.Write(callExpr.Args.Count > 0 ? ", NULL)" : "NULL)");
                    return;
                }
            case NativeTarget nativeTarget: _sb.Write(nativeTarget.Name + "("); WriteArgs(callExpr.Args); _sb.Write(")"); return;
            case DirectTarget directTarget: _sb.Ref(NativeNames.Unnamed(directTarget.Address), RefKind.Address, 0); _sb.Write("("); WriteArgs(callExpr.Args); _sb.Write(")"); return;
            case IndirectTarget indirectTarget:
                _sb.Write("((Il2CppMethodPointer)");
                WriteExpr(indirectTarget.Address, PrecUnary);
                _sb.Write(")(");
                WriteArgs(callExpr.Args);
                _sb.Write(")");
                return;
        }
    }

    private void WriteInvokerName(bool isInterface, MethodSig signature)
    {
        bool isVoid = signature.Return.Code == Et.Void;
        _sb.Write((isInterface ? "Interface" : "Virtual") + (isVoid ? "Action" : "Func") + "Invoker" + signature.Params.Length.ToString(CultureInfo.InvariantCulture));
        if (isVoid && signature.Params.Length == 0) return;
        _sb.Write("<");
        bool first = true;
        if (!isVoid) { CppNames.WriteType(_sb, _p, signature.Return); first = false; }
        foreach (var parameter in signature.Params)
        {
            if (!first) _sb.Write(", ");
            first = false;
            CppNames.WriteType(_sb, _p, parameter.Type);
            if (parameter.ByRef) _sb.Write("*");
        }
        _sb.Write(">");
    }

    private bool WriteExprCpp(Expr expression)
    {
        switch (expression)
        {
            case NullConst: _sb.Write("NULL"); return true;
            case StaticBase staticBase: _sb.Write("il2cpp_codegen_static_fields_for("); WriteTypeIndexCpp(staticBase.TypeIndex, false); _sb.Write("_il2cpp_TypeInfo_var)"); return true;
            case Undef: _sb.Write("0 /* undefined */"); return true;
            case StringLit stringLit: _sb.Write("il2cpp_string(\"" + Constants.EscapeString(stringLit.Value) + "\")"); return true;
            case FieldAccess fieldAccess:
                WriteExpr(fieldAccess.Object, PrecPrimary);
                _sb.Write(IsPointerLike(fieldAccess.Object) ? "->" : ".");
                _sb.Ref(CppNames.FieldName(FieldName(fieldAccess.FieldIndex)), RefKind.Field, fieldAccess.FieldIndex);
                return true;
            case StaticFieldAccess staticField:
                {
                    int owner = _p.Index.FieldOwner(staticField.FieldIndex);
                    string typeName = owner >= 0 ? CppNames.TypeBase(_p, owner) : "Unknown";
                    string typeInfo = owner >= 0 ? CppNames.TypeStruct(_p, owner) : "Unknown";
                    _sb.Write($"((");
                    _sb.Ref(typeName + "_StaticFields", RefKind.Type, Math.Max(owner, 0));
                    _sb.Write($"*)il2cpp_codegen_static_fields_for({typeInfo}_il2cpp_TypeInfo_var))->");
                    _sb.Ref(CppNames.FieldName(FieldName(staticField.FieldIndex)), RefKind.Field, staticField.FieldIndex);
                    return true;
                }
            case ArrayElem arrayElem: WriteExpr(arrayElem.Array, PrecPrimary); _sb.Write("->GetAt("); WriteExpr(Simplify.Fold(arrayElem.Index), 0); _sb.Write(")"); return true;
            case ArrayLength arrayLength: WriteExpr(arrayLength.Array, PrecPrimary); _sb.Write("->max_length"); return true;
            case StringLength stringLength: WriteExpr(stringLength.Str, PrecPrimary); _sb.Write("->length"); return true;
            case StringChar stringChar: WriteExpr(stringChar.Str, PrecPrimary); _sb.Write("->chars["); WriteExpr(Simplify.Fold(stringChar.Index), 0); _sb.Write("]"); return true;
            case NewObject newObject: _sb.Write("il2cpp_new<"); WriteTypeIndexCpp(newObject.TypeIndex, false); _sb.Write(">()"); return true;
            case NewWithCtor newWithCtor:
                {
                    var method = _p.Methods[newWithCtor.MethodIndex];
                    var signature = _m.Sig(newWithCtor.MethodIndex);
                    _sb.Write("il2cpp_new<");
                    WriteTypeIndexCpp(newWithCtor.TypeIndex, false);
                    _sb.Write(">(");
                    _sb.Ref(CppNames.MethodName(_p, method), RefKind.Method, newWithCtor.MethodIndex);
                    foreach (var (a, i) in newWithCtor.Args.Select((a, i) => (a, i)))
                    {
                        _sb.Write(", ");
                        if (i < signature.Params.Length) WriteCoerced(a, _m.ToCs(signature.Params[i].Type)); else WriteExpr(a, 2);
                    }
                    _sb.Write(")");
                    return true;
                }
            case NewArray newArray:
                {
                    var elementType = _p.TypeTable.Get(newArray.ElementTypeIndex);
                    _sb.Write("SZArrayNew<");
                    if (elementType.Element is { } elementTypeRef) CppNames.WriteType(_sb, _p, elementTypeRef); else _sb.Write("RuntimeObject*");
                    _sb.Write(">(");
                    WriteExpr(Simplify.Fold(newArray.Length), 0);
                    _sb.Write(")");
                    return true;
                }
            case IsInstOf isInstOf: _sb.Write(isInstOf.Throwing ? "Castclass(" : "IsInst("); WriteExpr(isInstOf.Obj, 2); _sb.Write(", "); WriteTypeIndexCpp(isInstOf.TypeIndex, false); _sb.Write("_il2cpp_TypeInfo_var)"); return true;
            case BoxOf boxOf: _sb.Write("Box("); WriteExpr(boxOf.Value, 2); _sb.Write(")"); return true;
            case UnboxValue unboxValue: _sb.Write("UnBox<"); _sb.Write(unboxValue.IsFloat ? (unboxValue.Bytes == 8 ? "double" : "float") : unboxValue.Bytes switch { 1 => unboxValue.Signed ? "int8_t" : "uint8_t", 2 => unboxValue.Signed ? "int16_t" : "uint16_t", 4 => unboxValue.Signed ? "int32_t" : "uint32_t", _ => unboxValue.Signed ? "int64_t" : "uint64_t" }); _sb.Write(">("); WriteExpr(unboxValue.Obj, 0); _sb.Write(")"); return true;
            case ClassOf classOf: WriteTypeIndexCpp(classOf.TypeIndex, false); _sb.Write("_il2cpp_TypeInfo_var"); return true;
            case TypeObjOf typeObjOf: _sb.Write("il2cpp_codegen_type_get_object("); WriteTypeIndexCpp(typeObjOf.TypeIndex, false); _sb.Write("_il2cpp_TypeInfo_var)"); return true;
            case MakeStruct makeStruct: WriteType(makeStruct.Type); _sb.Write("("); WriteArgs(makeStruct.Parts); _sb.Write(")"); return true;
            case AddrOf addrOf: _sb.Write("(&"); WriteExpr(addrOf.Inner, PrecUnary); _sb.Write(")"); return true;
            case NewValue newValue: WriteType(newValue.Type); _sb.Write("("); WriteArgs(newValue.Args); _sb.Write(")"); return true;
            case CallExpr callExpr: WriteCppCall(callExpr); return true;
            case FUn floatUnary when floatUnary.Op != FOp.Neg: _sb.Write(CppMath(floatUnary.Op, floatUnary.IsDouble) + "("); WriteExpr(floatUnary.A, 0); _sb.Write(")"); return true;
            case FBin floatBinary when floatBinary.Op is FOp.Max or FOp.Min: _sb.Write(CppMath(floatBinary.Op, floatBinary.IsDouble) + "("); WriteExpr(floatBinary.A, 0); _sb.Write(", "); WriteExpr(floatBinary.B, 0); _sb.Write(")"); return true;
        }
        return false;
    }

    private void WriteTypeIndexCpp(int typeIndex, bool pointer) => CppNames.WriteType(_sb, _p, _p.TypeTable.Get(typeIndex), pointer);

    private void WriteConst(Const constant) => _sb.Write(ConstText(constant));

    internal static string ConstText(Const constant)
    {
        long constantValue = constant.Width == 32 ? (int)constant.Value : constant.Value;
        if (constantValue >= -9999 && constantValue <= 9999) return constantValue.ToString(CultureInfo.InvariantCulture);
        if (constantValue < 0 && constantValue >= int.MinValue) return constantValue.ToString(CultureInfo.InvariantCulture);
        if (constantValue < 0 && constantValue > long.MinValue) return "-0x" + (-constantValue).ToString("X", CultureInfo.InvariantCulture);
        return "0x" + constantValue.ToString("X", CultureInfo.InvariantCulture) + (constant.Width == 64 && constantValue > int.MaxValue ? "L" : "");
    }

    internal static string FormatFloat(FConst floatConstant)
    {
        double floatValue = floatConstant.Value;
        if (double.IsNaN(floatValue)) return floatConstant.IsDouble ? "double.NaN" : "float.NaN";
        if (double.IsPositiveInfinity(floatValue)) return floatConstant.IsDouble ? "double.PositiveInfinity" : "float.PositiveInfinity";
        if (double.IsNegativeInfinity(floatValue)) return floatConstant.IsDouble ? "double.NegativeInfinity" : "float.NegativeInfinity";
        if (Constants.FloatLimitName(floatValue, floatConstant.IsDouble) is { } limitName) return limitName;
        return floatConstant.IsDouble ? Constants.DoubleLiteral(floatValue) : ((float)floatValue).ToString("R", CultureInfo.InvariantCulture) + "f";
    }

    private void WriteNarrow(Expr inner, int width)
    {
        string type = width switch { 32 => "int", 16 => "short", 8 => "byte", _ => "long" };
        var csType = TypeOf(inner);
        if (csType.IsInteger && csType.Bits == width) { WriteExpr(inner, PrecUnary); return; }
        if (csType.Kind == CsKind.Struct) { WriteExpr(inner, PrecUnary); return; }
        if (csType.Kind == CsKind.Bool && width <= 32) { WriteExpr(inner, PrecUnary); return; }
        if (csType.IsFloating) { WriteExpr(inner, PrecUnary); return; }
        _sb.Write("(" + type + ")");
        WriteExpr(inner, PrecUnary);
    }

    private void WriteExtended(Ext extend)
    {
        var csType = TypeOf(extend.A);

        if (csType.IsInteger && csType.Bits == extend.FromBits || csType.Kind == CsKind.Bool) { WriteExpr(extend.A, PrecUnary); return; }
        string type = (extend.Signed, extend.FromBits) switch
        {
            (true, 8) => "sbyte",
            (false, 8) => "byte",
            (true, 16) => "short",
            (false, 16) => "ushort",
            (true, 32) => "int",
            _ => "uint",
        };
        _sb.Write("(" + type + ")");
        WriteExpr(extend.A, PrecUnary);
    }

    private string OpText(BinOp op) => op switch
    {
        BinOp.Add => "+",
        BinOp.Sub => "-",
        BinOp.Mul => "*",
        BinOp.SDiv or BinOp.UDiv => "/",
        BinOp.And => "&",
        BinOp.Or => "|",
        BinOp.Xor => "^",
        BinOp.Shl => "<<",
        BinOp.LShr or BinOp.AShr => ">>",
        _ => "?",
    };

    private void WriteBin(Bin binary)
    {
        if (binary.Op is BinOp.Ror or BinOp.SMulH or BinOp.UMulH)
        {
            _sb.Write(binary.Op == BinOp.Ror ? "RotateRight(" : binary.Op == BinOp.SMulH ? "MulHigh(" : "MulHighUnsigned(");
            WriteExpr(binary.A, 0); _sb.Write(", "); WriteExpr(binary.B, 0); _sb.Write(")");
            return;
        }
        int prec = Prec(binary);
        void Operand(Expr operandExpr, int minPrec, bool isShiftCount)
        {
            if (UnsignedCasts.NeedsOperandCast(binary.Op, isShiftCount) && !(TypeOf(operandExpr).IsInteger && !TypeOf(operandExpr).Signed))
            {
                _sb.Write(binary.Width == 32 ? "(uint)" : "(ulong)");
                WriteExpr(operandExpr, PrecUnary);
            }
            else WriteExpr(operandExpr, minPrec);
        }
        if (binary.Op is BinOp.Add or BinOp.Sub && NegatedOffset(binary.B) is { } magnitude) { WriteExpr(binary.A, prec); _sb.Write(binary.Op == BinOp.Add ? " - " : " + "); _sb.Write(magnitude.ToString(CultureInfo.InvariantCulture)); return; }
        bool isShift = binary.Op is BinOp.Shl or BinOp.LShr or BinOp.AShr;
        Operand(binary.A, prec, false);
        _sb.Write($" {OpText(binary.Op)} ");
        Operand(binary.B, prec + 1, isShift);
    }

    internal static long? NegatedOffset(Expr expression) => expression switch
    {
        Const { Width: 64, Value: < 0 and > long.MinValue } constant => -constant.Value,
        Const { Width: 32 } constant when (int)constant.Value is < 0 and > int.MinValue => -(long)(int)constant.Value,
        _ => null,
    };

    private void WriteUn(Un unary)
    {
        switch (unary.Op)
        {
            case UnOp.Neg: WriteNegated(unary.A); break;
            case UnOp.Not: _sb.Write("~"); WriteExpr(unary.A, PrecUnary); break;
            default: _sb.Write(unary.Op + "("); WriteExpr(unary.A, 0); _sb.Write(")"); break;
        }
    }

    private void WriteNegated(Expr operand)
    {
        _sb.Write("-");
        if (!StartsWithMinus(operand)) { WriteExpr(operand, PrecUnary); return; }
        _sb.Write("(");
        WriteExpr(operand, 0);
        _sb.Write(")");
    }

    internal static bool StartsWithMinus(Expr expression) => expression switch
    {
        Un { Op: UnOp.Neg } or FUn { Op: FOp.Neg } => true,
        Const constant => ConstText(constant).StartsWith('-'),
        FConst floatConstant => FormatFloat(floatConstant).StartsWith('-'),
        _ => false,
    };

    private void WriteFBin(FBin floatBinary)
    {
        if (floatBinary.Op is FOp.Max or FOp.Min)
        {
            _sb.Write(MathCall(floatBinary.Op, floatBinary.IsDouble, _compileSafe) + "(");
            WriteExpr(floatBinary.A, 0); _sb.Write(", "); WriteExpr(floatBinary.B, 0); _sb.Write(")");
            return;
        }
        int prec = Prec(floatBinary);
        string op = floatBinary.Op switch { FOp.Add => "+", FOp.Sub => "-", FOp.Mul => "*", _ => "/" };
        var operandType = floatBinary.IsDouble ? CsType.Double : CsType.Single;
        WriteExpected(floatBinary.A, operandType, prec);
        _sb.Write($" {op} ");
        WriteExpected(floatBinary.B, operandType, prec + 1);
    }

    private void WriteMathCall(Intrinsic intrinsic, string method, bool isDouble)
    {
        if (method == MathCalls.Remainder)
        {
            int prec = Prec(new FBin(FOp.Mul, intrinsic.Args[0], intrinsic.Args[1], isDouble));
            _sb.Write("(");
            WriteExpr(intrinsic.Args[0], prec);
            _sb.Write(" % ");
            WriteExpr(intrinsic.Args[1], prec + 1);
            _sb.Write(")");
            return;
        }
        _sb.Write(MathCalls.CSharpName(method, isDouble, _compileSafe) + "(");
        WriteArgs(intrinsic.Args);
        _sb.Write(")");
    }

    private void WriteFUn(FUn floatUnary)
    {
        switch (floatUnary.Op)
        {
            case FOp.Neg: WriteNegated(floatUnary.A); break;
            default: _sb.Write(MathCall(floatUnary.Op, floatUnary.IsDouble, _compileSafe) + "("); WriteExpr(floatUnary.A, 0); _sb.Write(")"); break;
        }
    }

    internal static string MathCall(FOp op, bool isDouble, bool compileSafe = false)
    {
        string type = (compileSafe ? "System." : "") + (isDouble ? "Math" : "MathF");
        return op switch
        {
            FOp.Abs => type + ".Abs",
            FOp.Sqrt => type + ".Sqrt",
            FOp.Floor => type + ".Floor",
            FOp.Ceil => type + ".Ceiling",
            FOp.Trunc => type + ".Truncate",
            FOp.Max => type + ".Max",
            FOp.Min => type + ".Min",
            _ => type + ".Round",
        };
    }

    private void WriteCvt(Cvt conversion)
    {
        string type = conversion.Kind switch
        {
            CvtKind.SIntToFloat or CvtKind.UIntToFloat => conversion.ToBits == 64 ? "double" : "float",
            CvtKind.FloatToSInt => conversion.ToBits == 64 ? "long" : "int",
            CvtKind.FloatToUInt => conversion.ToBits == 64 ? "ulong" : "uint",
            CvtKind.FloatToFloat => conversion.ToBits == 64 ? "double" : "float",
            CvtKind.BitsToFloat => conversion.ToBits == 64 ? "BitConverter.Int64BitsToDouble" : "BitConverter.Int32BitsToSingle",
            _ => conversion.FromBits == 64 ? "BitConverter.DoubleToInt64Bits" : "BitConverter.SingleToInt32Bits",
        };
        if (conversion.Kind is CvtKind.BitsToFloat or CvtKind.FloatToBits) { _sb.Write(type + "("); WriteExpr(conversion.A, 0); _sb.Write(")"); return; }
        _sb.Write("(" + type + ")");
        if (SourceCast(conversion, TypeOf(conversion.A)) is { } sourceCast) _sb.Write(sourceCast);
        WriteExpr(conversion.A, PrecUnary);
    }

    internal static string? SourceCast(Cvt conversion, CsType source)
    {
        if (!source.IsInteger || source.Kind == CsKind.Bool) return null;
        if (conversion.Kind == CvtKind.UIntToFloat && source.Signed) return conversion.FromBits == 64 ? "(ulong)" : "(uint)";
        if (conversion.Kind == CvtKind.SIntToFloat && !source.Signed && source.Bits >= conversion.FromBits) return conversion.FromBits == 64 ? "(long)" : "(int)";
        return null;
    }

    private static bool IsSingleNaNCheck(Cmp compare) => Simplify.Fold(compare.B) is FConst || Simplify.Fold(compare.B).Equals(Simplify.Fold(compare.A));

    private void WriteCmp(Cmp compare)
    {
        if (compare.Cc == Cc.Vs)
        {
            string isNaN = compare.Width == 64 ? "double.IsNaN(" : "float.IsNaN(";
            _sb.Write(isNaN); WriteExpr(compare.A, 0); _sb.Write(")");
            if (IsSingleNaNCheck(compare)) return;
            _sb.Write(" || " + isNaN); WriteExpr(compare.B, 0); _sb.Write(")");
            return;
        }
        bool unsigned = compare.Cc is Cc.Hs or Cc.Lo or Cc.Hi or Cc.Ls;
        string op = compare.Cc switch
        {
            Cc.Eq => "==",
            Cc.Ne => "!=",
            Cc.Hs or Cc.Ge => ">=",
            Cc.Lo or Cc.Lt => "<",
            Cc.Hi or Cc.Gt => ">",
            Cc.Ls or Cc.Le => "<=",
            _ => "==",
        };
        int prec = Prec(compare);
        void Operand(Expr operandExpr)
        {
            var csType = TypeOf(operandExpr);
            if (unsigned && !compare.IsFloat && !(csType.IsInteger && !csType.Signed) && operandExpr is not Const)
            {
                _sb.Write(compare.Width == 32 ? "(uint)" : "(ulong)");
                WriteExpr(operandExpr, PrecUnary);
            }
            else if (unsigned && operandExpr is Const constant) _sb.Write(((ulong)constant.Value & Simplify.MaskOf(compare.Width)).ToString(CultureInfo.InvariantCulture));
            else WriteExpr(operandExpr, prec + 1);
        }

        var other = compare.B is Const ? TypeOf(compare.A) : TypeOf(compare.B);
        Operand(compare.A);
        _sb.Write($" {op} ");
        if (compare.B is Const && !compare.IsFloat && !unsigned && (other.Kind == CsKind.Ref || (other.Kind == CsKind.Int && (other.Name == "char" || other.Ref is { TypeDef: >= 0 }))))
            WriteCoerced(compare.B, other);
        else Operand(compare.B);
    }

    private void WriteRawLoad(Load load)
    {
        string type = load.IsFloat ? (load.Bytes == 8 ? "double" : "float") : (load.Signed ? load.Bytes switch { 1 => "sbyte", 2 => "short", 4 => "int", _ => "long" } : load.Bytes switch { 1 => "byte", 2 => "ushort", 4 => "uint", _ => "ulong" });
        _sb.Write($"*({type}*)(");
        WriteExpr(load.Addr, 0);
        _sb.Write(")");
    }

    private string FieldName(int fieldIndex) => _p.FieldDisplayName(fieldIndex);

    private void WriteFieldAccess(FieldAccess fieldAccess, bool target = false)
    {
        if (!target && TryWriteListCount(fieldAccess)) return;
        string name = Identifier(PropertyForBackingField(fieldAccess.FieldIndex) ?? FieldName(fieldAccess.FieldIndex));
        if (!OmitsThis(fieldAccess.Object, name)) { WriteExpected(fieldAccess.Object, ReceiverType(_p.Index.FieldOwner(fieldAccess.FieldIndex)), PrecPrimary); _sb.Write("."); }
        _sb.Ref(name, RefKind.Field, fieldAccess.FieldIndex);
    }

    private void WriteExpected(Expr expression, CsType? expected, int minPrec)
    {
        _expected = expected;
        WriteExpr(expression, minPrec);
    }

    private CsType? ReceiverType(int typeDef)
    {
        if (typeDef < 0 || typeDef >= _p.Types.Length) return null;
        for (int owner = typeDef, depth = 0; owner >= 0 && owner < _p.Types.Length && depth < 16; owner = _p.Types[owner].DeclaringIndex, depth++)
            if (_p.Meta.Types[owner].GenericContainerIndex >= 0) return null;
        return _m.ClassType(typeDef);
    }

    private string? PropertyForBackingField(int fieldIndex)
    {
        if (BackingFields.PropertyName(FieldName(fieldIndex)) is not { } propertyName) return null;
        int owner = _p.Index.FieldOwner(fieldIndex);
        if (owner < 0 || owner >= _p.Meta.Types.Length) return null;
        var type = _p.Meta.Types[owner];
        for (int i = type.PropertyStart; i < type.PropertyStart + type.PropertyCount && i < _p.Meta.Properties.Length; i++)
        {
            var property = _p.Meta.Properties[i];
            if ((property.Set >= 0 || !_inStore) && _p.Meta.GetString(property.NameIndex) == propertyName) return propertyName;
        }
        return null;
    }

    private bool OmitsThis(Expr receiver, string name) =>
        !_cpp && receiver is VarRef { Var: var variable } && variable.Name == "this" && !_names.Values.Contains(name);

    private bool OmitsOwnType(int owner, string name) =>
        !_cpp && !_ctx.IsNative && owner == _ctx.Sig.DeclaringType && _p.Meta.Types[owner].GenericContainerIndex < 0 && !_names.Values.Contains(name);

    private void WriteTypeIndex(int typeIndex)
    {
        var typeRef = _p.TypeTable.Get(typeIndex);
        WriteTypeRef(typeRef);
    }

    private bool IsDelegateDef(int typeDef) => _m.Ancestors(typeDef).Any(t => _m.IsSystemType(t, "MulticastDelegate"));

    private void WriteNew(NewWithCtor newWithCtor)
    {
        _sb.Write("new ");
        WriteTypeIndex(newWithCtor.TypeIndex);
        _sb.Write("(");
        if (newWithCtor.Args.Count == 2 && newWithCtor.Args[1] is MethodInfoOf methodInfoOf && _p.TypeTable.Get(newWithCtor.TypeIndex) is { TypeDef: >= 0 } delegateTypeRef && IsDelegateDef(delegateTypeRef.TypeDef))
        {
            var target = newWithCtor.Args[0];
            var method = _p.Methods[methodInfoOf.MethodIndex];
            if (target is Const { Value: 0 } or NullConst) WriteTypeRef(_m.ClassType(method.TypeIndex).Ref!);
            else WriteExpr(target, PrecPrimary);
            _sb.Write(".");
            _sb.Ref(Identifier(_p.Names.Method(methodInfoOf.MethodIndex)), RefKind.Method, methodInfoOf.MethodIndex);
            _sb.Write(")");
            return;
        }
        var signature = _m.Sig(newWithCtor.MethodIndex);
        WriteArgsTyped(newWithCtor.Args, signature, 0);
        _sb.Write(")");
    }

    private void WriteNewArray(NewArray newArray)
    {
        var arrayTypeRef = _p.TypeTable.Get(newArray.ElementTypeIndex);
        _sb.Write("new ");
        TypeRef inner = arrayTypeRef.Element ?? new TypeRef { Code = Et.Object };
        int jagged = 0;
        while (inner.Code == Et.SzArray && inner.Element is { } nested)
        {
            inner = nested;
            jagged++;
        }
        WriteTypeRef(inner);
        _sb.Write("[");
        WriteExpr(Simplify.Fold(newArray.Length), 0);
        _sb.Write("]");
        for (int i = 0; i < jagged; i++) _sb.Write("[]");
    }

    private void WriteArgs(IReadOnlyList<Expr> args)
    {
        for (int i = 0; i < args.Count; i++)
        {
            if (i > 0) _sb.Write(", ");
            WriteExpr(args[i], 2);
        }
    }

    private void WriteArgsTyped(IReadOnlyList<Expr> args, MethodSig signature, int firstParam, bool groups = false)
    {
        for (int i = 0; i < args.Count; i++)
        {
            if (i > 0) _sb.Write(", ");
            int parameterIndex = i + firstParam;
            if (parameterIndex < signature.Params.Length)
            {
                var parameter = signature.Params[parameterIndex];
                if (parameter.ByRef) { _sb.Write(parameter.IsOut ? "out " : "ref "); WriteExpr(StripAddress(args[i]), 2); continue; }
                if (groups && TryWriteDelegateArgument(args[i])) continue;
                WriteCoerced(args[i], _m.ToCs(parameter.Type));
            }
            else WriteExpr(args[i], 2);
        }
    }

    private static Expr StripAddress(Expr expression) => expression is AddrOf addrOf ? addrOf.Inner : expression;

    private void WriteMakeStruct(MakeStruct makeStruct)
    {
        if (RebuildSource(makeStruct) is { } source) { WriteExpr(source, 0); return; }
        _sb.Write("new ");
        if (makeStruct.Type.Ref is not null) WriteType(makeStruct.Type); else _sb.Write(makeStruct.Type.Name);
        _sb.Write("(");
        if (HfaPartType(makeStruct) is { } partType)
        {
            for (int i = 0; i < makeStruct.Parts.Count; i++)
            {
                if (i > 0) _sb.Write(", ");
                WriteExpected(makeStruct.Parts[i], partType, 2);
            }
        }
        else WriteArgs(makeStruct.Parts);
        _sb.Write(")");
    }

    private CsType? HfaPartType(MakeStruct makeStruct)
    {
        if (makeStruct.Type.Ref is not { TypeDef: >= 0 } typeRef) return null;
        var layout = _m.Layout(typeRef);
        if (!layout.IsHfa || layout.HfaCount != makeStruct.Parts.Count) return null;
        return layout.HfaDouble ? CsType.Double : CsType.Single;
    }

    private Expr? RebuildSource(MakeStruct makeStruct)
    {
        if (makeStruct.Parts.Count == 0 || makeStruct.Type.Ref is not { TypeDef: >= 0 } typeRef) return null;
        if (makeStruct.Parts[0] is not StructPart { Struct: var source }) return null;
        if (TypeOf(source).Ref is not { TypeDef: var sourceType } || sourceType != typeRef.TypeDef) return null;
        for (int i = 0; i < makeStruct.Parts.Count; i++)
            if (makeStruct.Parts[i] is not StructPart part || part.Index != i || part.Struct != source) return null;
        return source;
    }

    private void WritePart(StructPart structPart)
    {
        WriteExpr(structPart.Struct, PrecPrimary);
        _sb.Write(".");
        var structType = TypeOf(structPart.Struct);
        string name = "part" + structPart.Index;
        if (structType.Ref is { TypeDef: >= 0 } typeRef)
        {
            var names = new List<(string, int)>();
            FlattenMembers(typeRef.TypeDef, "", names, 0);
            if (structPart.Index < names.Count) name = names[structPart.Index].Item1;
        }
        _sb.Write(_cpp ? name : CSharpIdentifier.Qualified(name, _compileSafe));
    }

    private void FlattenMembers(int typeDef, string prefix, List<(string, int)> names, int depth)
    {
        if (depth > 3) return;
        var typeDefinition = _p.Meta.Types[typeDef];
        for (int i = 0; i < typeDefinition.FieldCount; i++)
        {
            int fieldIndex = typeDefinition.FieldStart + i;
            if ((_p.FieldAttributes(fieldIndex) & 0x50) != 0) continue;
            var fieldType = _p.TypeTable.Get(_p.Meta.Fields[fieldIndex].TypeIndex);
            string memberName = prefix + _p.FieldDisplayName(fieldIndex);
            if (fieldType.Code == Et.ValueType && fieldType.TypeDef >= 0 && !_p.Types[fieldType.TypeDef].IsEnum) FlattenMembers(fieldType.TypeDef, memberName + ".", names, depth + 1);
            else names.Add((memberName, fieldIndex));
        }
    }

    private void WriteCall(CallExpr callExpr)
    {
        switch (callExpr.Target)
        {
            case ManagedTarget managedTarget: WriteManagedCall(callExpr, managedTarget.MethodIndex, managedTarget.GenericIndex); break;
            case VirtualTarget virtualTarget: WriteManagedCall(callExpr, virtualTarget.MethodIndex, -1); break;
            case NativeTarget nativeTarget: WriteNativeCall(callExpr, nativeTarget.Name); break;
            case DirectTarget directTarget: WriteDirectCall(callExpr, directTarget.Address); break;
            case IndirectTarget indirectTarget:
                if (_compileSafe) { WriteUnsupportedExpression("indirect native call"); break; }
                _sb.Write("CallIndirect(");
                WriteExpr(indirectTarget.Address, 0);
                foreach (var argument in callExpr.Args) { _sb.Write(", "); WriteExpr(argument, 2); }
                _sb.Write(")");
                break;
        }
    }

    private void WriteNativeCall(CallExpr callExpr, string name)
    {
        if (!_compileSafe)
        {
            _sb.Write(name + "(");
            WriteArgs(callExpr.Args);
            _sb.Write(")");
            return;
        }
        var libraries = _p.Image.Imports
            .Where(symbol => string.Equals(symbol.Name, name, StringComparison.Ordinal))
            .Select(symbol => symbol.Library)
            .Where(library => !string.IsNullOrWhiteSpace(library))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        string identity = libraries.Length == 1 ? libraries[0] + "!" + name : name;
        WriteUnsupportedExpression("native call " + identity + " (signature unknown)");
    }

    private void WriteDirectCall(CallExpr callExpr, ulong address)
    {
        var variants = _p.GenericMethodsByAddress.GetValueOrDefault(address) ?? new List<GenericMethodInfo>();
        var mappedMethods = _p.MethodsByAddress.GetValueOrDefault(address) ?? new List<int>();

        if (variants.Count == 1 && (mappedMethods.Count == 0 || mappedMethods.All(index => index == variants[0].MethodDefIndex)))
        {
            WriteManagedCall(callExpr, variants[0].MethodDefIndex, variants[0].SpecIndex);
            return;
        }
        if (variants.Count == 0 && MethodLifter.ResolveUniqueMethod(_p.MethodsByAddress, address) is { } methodIndex)
        {
            WriteManagedCall(callExpr, methodIndex, -1);
            return;
        }

        var candidates = variants.Select(variant => variant.MethodDefIndex)
            .Concat(mappedMethods)
            .Select(index => _p.MethodDisplay(_p.Methods[index]))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var function = _p.Image.FunctionAt(address);
        string? displayName = function is { } known && known.Addr == address ? known.DisplayName : null;
        string name = NativeNames.ForCSharp(address, displayName, function?.Aliases);
        if (_compileSafe)
        {
            WriteUnsupportedExpression(candidates.Count > 1 ? $"shared code call at 0x{address:X} ({string.Join(", ", candidates)})" : $"native call {name} at 0x{address:X}");
            return;
        }
        if (candidates.Count > 1) _sb.Write("/* one of: " + string.Join(", ", candidates).Replace("*/", "* /") + " */ ");
        _sb.Ref(name.StartsWith("unresolved_", StringComparison.Ordinal) ? NativeNames.Unnamed(address) : Il2CppLowering.Sanitize(name), RefKind.Address, 0);
        _sb.Write("(");
        WriteArgs(callExpr.Args);
        _sb.Write(")");
    }

    private void WriteManagedCall(CallExpr callExpr, int methodIndex, int genericIndex)
    {
        var method = _p.Methods[methodIndex];
        var genericInstance = genericIndex >= 0 ? _ctx.Env.GenericOf(genericIndex) : null;
        var signature = _m.Sig(methodIndex, genericInstance);
        string name = method.Name;
        var args = callExpr.Args;
        int first = 0;

        if (name == "Invoke" && !signature.IsStatic && args.Count >= 1 && IsDelegateDef(signature.DeclaringType))
        {
            var delegateSignature = _m.SigInstantiated(methodIndex, TypeOf(args[0]).Ref?.Args ?? Array.Empty<TypeRef>());
            WriteExpr(StripAddress(args[0]), PrecPrimary);
            _sb.Write("(");
            WriteArgsTyped(args.Skip(1).ToList(), delegateSignature, 0);
            _sb.Write(")");
            return;
        }

        if (name == "GetTypeFromHandle" && args.Count == 1 && args[0] is TypeObjOf typeObjOf) { _sb.Write("typeof("); WriteTypeIndex(typeObjOf.TypeIndex); _sb.Write(")"); return; }

        if (!signature.IsStatic && args.Count == 1 && name.StartsWith("get_", StringComparison.Ordinal) && signature.Params.Length == 0)
        {
            WriteExpected(StripAddress(args[0]), ReceiverType(signature.DeclaringType), PrecPrimary); _sb.Write("."); _sb.Ref(Identifier(name[4..]), RefKind.Method, methodIndex); return;
        }
        if (signature.IsStatic && args.Count == 0 && name.StartsWith("get_", StringComparison.Ordinal))
        {
            WriteTypeRef(_m.ClassType(signature.DeclaringType).Ref!); _sb.Write("."); _sb.Ref(Identifier(name[4..]), RefKind.Method, methodIndex); return;
        }
        if (!signature.IsStatic && IndexerAccessors.IsGetter(name, _m.IsSystemType(signature.DeclaringType, "String"), args.Count)) { WriteExpected(StripAddress(args[0]), ReceiverType(signature.DeclaringType), PrecPrimary); _sb.Write("["); WriteExpr(args[1], 0); _sb.Write("]"); return; }
        if (!_cpp && args.All(arg => arg is not Undef) && IsStringConcat(methodIndex, args.Count))
        {
            WriteStringConcat(args);
            return;
        }
        if (signature.IsStatic && args.Count == 2 && signature.Params.Length == 2 && BinaryOperator(name) is { } operatorText)
        {
            WriteCoerced(args[0], _m.ToCs(signature.Params[0].Type)); _sb.Write($" {operatorText} "); WriteCoerced(args[1], _m.ToCs(signature.Params[1].Type)); return;
        }
        if (name is ".ctor") { _sb.Write(signature.DeclaringType == _ctx.Sig.DeclaringType ? "this" : "base"); _sb.Write("("); WriteArgsTyped(args.Skip(1).ToList(), signature, 0); _sb.Write(")"); return; }
        if (UnityConversions.IsObjectToBoolOrObject(name, signature.IsStatic, args.Count, _p.Types[signature.DeclaringType].Namespace, _p.Types[signature.DeclaringType].Name))
        {
            WriteExpr(StripAddress(args[0]), PrecPrimary); return;
        }
        if (ConversionCalls.IsStaticConversion(name, signature.IsStatic, args.Count))
        {
            _sb.Write("("); WriteType(_m.ToCs(signature.Return)); _sb.Write(")"); WriteExpr(StripAddress(args[0]), PrecUnary); return;
        }
        if (!_cpp && signature.IsStatic && args.Count >= 1 && StripAddress(args[0]) is not Const && _m.IsExtensionMethod(methodIndex))
        {
            WriteExpr(StripAddress(args[0]), PrecPrimary);
            _sb.Write(".");
            _sb.Ref(Identifier(_p.Names.Method(methodIndex)), RefKind.Method, methodIndex);
            WriteMethodTypeArgs(methodIndex, genericInstance, args);
            _sb.Write("(");
            WriteArgsTyped(WithoutDefaults(args.ToList(), methodIndex, signature).Skip(1).ToList(), signature, 1, groups: !HasOverloads(methodIndex));
            _sb.Write(")");
            return;
        }

        if (signature.IsStatic || args.Count == 0)
        {
            if (!signature.IsStatic || !OmitsOwnType(signature.DeclaringType, Identifier(_p.Names.Method(methodIndex)))) { WriteTypeRef(_m.ClassType(signature.DeclaringType).Ref!); _sb.Write("."); }
        }
        else
        {
            var receiver = StripAddress(args[0]);
            if (!OmitsThis(receiver, Identifier(_p.Names.Method(methodIndex)))) { WriteExpected(receiver, ReceiverType(signature.DeclaringType), PrecPrimary); _sb.Write("."); }
            first = 1;
        }
        _sb.Ref(Identifier(_p.Names.Method(methodIndex)), RefKind.Method, methodIndex);
        WriteMethodTypeArgs(methodIndex, genericInstance, args);
        _sb.Write("(");
        WriteArgsTyped(WithoutDefaults(args.Skip(first).ToList(), methodIndex, signature), signature, 0, groups: !_cpp && !HasOverloads(methodIndex));
        _sb.Write(")");
    }

    private void WriteMethodTypeArgs(int methodIndex, GenericMethodInfo? genericInstance, IReadOnlyList<Expr> args)
    {
        if (genericInstance is not { MethodArgs.Length: > 0 } || InfersMethodTypeArgs(methodIndex, genericInstance, args)) return;
        _sb.Write("<");
        for (int i = 0; i < genericInstance.MethodArgs.Length; i++) { if (i > 0) _sb.Write(", "); WriteTypeRef(genericInstance.MethodArgs[i]); }
        _sb.Write(">");
    }

    private bool InfersMethodTypeArgs(int methodIndex, GenericMethodInfo genericInstance, IReadOnlyList<Expr> args)
    {
        var declared = _m.Sig(methodIndex);
        int first = declared.IsStatic ? 0 : 1;
        var parameters = new List<(int GenericNumber, bool ArgMatches)>();
        for (int i = 0; i < declared.Params.Length; i++)
        {
            var type = declared.Params[i].Type;
            bool isMethodVariable = type.Code == Et.MVar && !type.ByRef && type.GenericParam >= 0 && type.GenericParam < _p.Meta.GenericParams.Length;
            int number = isMethodVariable ? _p.Meta.GenericParams[type.GenericParam].Num : -1;
            bool matches = number >= 0 && number < genericInstance.MethodArgs.Length && i + first < args.Count
                && TypeArgInference.SameType(TypeOf(args[i + first]), _m.ToCs(genericInstance.MethodArgs[number]));
            parameters.Add((number, matches));
        }
        return TypeArgInference.Infers(genericInstance.MethodArgs.Length, parameters);
    }

    private static string? BinaryOperator(string name) => name switch
    {
        "op_Addition" => "+",
        "op_Subtraction" => "-",
        "op_Multiply" => "*",
        "op_Division" => "/",
        "op_Equality" => "==",
        "op_Inequality" => "!=",
        "op_LessThan" => "<",
        "op_GreaterThan" => ">",
        "op_LessThanOrEqual" => "<=",
        "op_GreaterThanOrEqual" => ">=",
        "op_Modulus" => "%",
        _ => null,
    };
}
