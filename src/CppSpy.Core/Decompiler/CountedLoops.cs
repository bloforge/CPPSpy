namespace CppSpy.Core.Decompiler;

internal static class CountedLoops
{
    internal const string IndexName = "i";

    private sealed record Shape(Var Counter, Var? Next, Var Array, long Offset, long First, List<Node> Body, int At, Expr? Rest);

    public static void Fold(List<Node> body, Func<Expr, CsType> typeOf) => Fold(body, body, typeOf);

    private static void Fold(List<Node> list, List<Node> method, Func<Expr, CsType> typeOf)
    {
        for (int i = 0; i < list.Count; i++)
        {
            foreach (var nested in Children(list[i])) Fold(nested, method, typeOf);
            if (list[i] is not IfNode guard || Match(guard, method) is not { } shape) continue;
            var loop = Rewrite(shape, method, typeOf);
            if (shape.At > 0 || guard.Then.Count > 2 || guard.Else is { Count: > 0 })
            {
                guard.Then.RemoveRange(shape.At, 2);
                guard.Then.Insert(shape.At, loop);
                continue;
            }
            if (shape.Rest is not null)
            {
                guard.Cond = shape.Rest;
                guard.Then = [loop];
                continue;
            }
            list[i] = loop;
            if (i == 0 || loop is not ForEachNode forEach || list[i - 1] is not StmtNode { Stmt: Assign { Dst: var source, Value: var collection } } || source != shape.Array) continue;
            if (Definitions(method, source) != 1 || Count(method, source) != 2) continue;
            forEach.Collection = collection;
            list.RemoveAt(--i);
        }
    }

    private static Shape? Match(IfNode guard, List<Node> method)
    {
        Expr? rest = null;
        var bounds = GuardBound(guard.Cond);
        if (bounds is null && guard.Cond is BoolAnd { A: var first, B: var second } && GuardBound(second) is { } inner) (bounds, rest) = (inner, first);
        if (bounds is not { } found) return null;
        var (array, bound) = found;
        int at = guard.Then.FindIndex(node => node is WhileNode { Cond: null }) - 1;
        if (at < 0 || guard.Then[at] is not StmtNode { Stmt: Assign { Dst: var counter, Value: var initial } } || guard.Then[at + 1] is not WhileNode loop) return null;
        if (rest is not null && (at > 0 || guard.Then.Count > 2 || guard.Else is { Count: > 0 })) return null;
        if (Wide(initial) is not Const { Value: var start } || Defines(guard.Then.GetRange(0, at), array)) return null;
        if (Tail(loop.Body, counter, array) is not { } tail) return null;
        var (length, offset, next) = tail;
        long begin = start + offset;
        if (begin < 0 || bound != begin + 1 || array == counter || array == next) return null;

        var body = loop.Body.GetRange(0, loop.Body.Count - length);
        var pair = guard.Then.GetRange(at, 2);
        if (!Plain(body, nested: false) || Defines(body, counter) || Defines(body, array) || !OffsetOnly(body, counter, offset)) return null;
        if (next is not null && (Count(body, next) > 0 || Count(method, next) != Count(pair, next))) return null;
        if (Count(method, counter) != Count(pair, counter)) return null;
        return new Shape(counter, next, array, offset, begin, body, at, rest);
    }

    private static Node Rewrite(Shape shape, List<Node> method, Func<Expr, CsType> typeOf)
    {
        if (shape.First == 0 && ForEach(shape, method, typeOf) is { } forEach) return forEach;
        var index = Il2CppLowering.NewTemp(CsType.Int32);
        index.Bits = 32;
        index.Name = IndexName;
        Substitute(shape.Body, shape.Counter, shape.Offset, new VarRef(index));
        var init = new Assign(index, new Const(shape.First, 32));
        index.Def = init;
        var step = new Assign(index, new Bin(BinOp.Add, new VarRef(index), new Const(1, 32), 32));
        var condition = new Cmp(Cc.Lt, new VarRef(index), new ArrayLength(new VarRef(shape.Array)), 32);
        return new ForNode([new StmtNode(init)], condition, [new StmtNode(step)], shape.Body);
    }

    private static ForEachNode? ForEach(Shape shape, List<Node> method, Func<Expr, CsType> typeOf)
    {
        if (CountElements(shape.Body, shape) != Count(shape.Body, shape.Counter) || shape.Body.Count == 0) return null;
        if (shape.Body[0] is StmtNode { Stmt: Assign { Dst: var item, Value: ArrayElem element } } && IsElement(element, shape)
            && item != shape.Array && Count(shape.Body, shape.Counter) == 1 && Definitions(method, item) == 1 && Count(method, item) == Count(shape.Body, item))
        {
            var rest = shape.Body.GetRange(1, shape.Body.Count - 1);
            return new ForEachNode(item, new VarRef(shape.Array), rest);
        }
        if (Count(shape.Body, shape.Counter) != 1 || Leading(shape.Body[0]) is not { } leading || FirstElement(leading, shape) is not { } read) return null;
        var type = typeOf(read);
        if (!type.IsKnown) return null;
        var variable = Il2CppLowering.NewTemp(type);
        variable.Bits = read.Bits;
        variable.Def = new Assign(variable, read);
        Substitute([shape.Body[0]], shape.Counter, shape.Offset, new VarRef(variable), element: shape.Array);
        return new ForEachNode(variable, new VarRef(shape.Array), shape.Body);
    }

    private static Expr? Leading(Node node) => node switch
    {
        StmtNode { Stmt: ExprStmt statement } => statement.Value,
        StmtNode { Stmt: Assign assign } => assign.Value,
        IfNode ifNode => ifNode.Cond,
        _ => null,
    };

    private static ArrayElem? FirstElement(Expr expression, Shape shape)
    {
        while (true)
        {
            if (expression is ArrayElem element && IsElement(element, shape)) return element;
            if (expression is AddrOf) return null;
            var first = ExprUtil.Children(expression).FirstOrDefault();
            if (first is null) return null;
            expression = first;
        }
    }

    private static bool IsElement(ArrayElem element, Shape shape) =>
        Wide(element.Array) is VarRef { Var: var array } && array == shape.Array && Offset(element.Index) == (shape.Counter, shape.Offset);

    private static (Var Array, long Bound)? GuardBound(Expr condition) => condition switch
    {
        Cmp { Cc: Cc.Ge, A: var length, B: var bound } when LengthOf(length) is { } array && Wide(bound) is Const constant => (array, constant.Value),
        Cmp { Cc: Cc.Gt, A: var length, B: var bound } when LengthOf(length) is { } array && Wide(bound) is Const constant => (array, constant.Value + 1),
        Cmp { Cc: Cc.Le, A: var bound, B: var length } when LengthOf(length) is { } array && Wide(bound) is Const constant => (array, constant.Value),
        Cmp { Cc: Cc.Lt, A: var bound, B: var length } when LengthOf(length) is { } array && Wide(bound) is Const constant => (array, constant.Value + 1),
        _ => null,
    };

    private static (Var Counter, long Offset)? Exit(Expr condition, Var array) => condition switch
    {
        Cmp { Cc: Cc.Ge or Cc.Hs, A: var index, B: var length } when LengthOf(length) == array => Offset(index),
        Cmp { Cc: Cc.Le or Cc.Ls, A: var length, B: var index } when LengthOf(length) == array => Offset(index),
        _ => null,
    };

    private static (int Length, long Offset, Var? Next)? Tail(List<Node> body, Var counter, Var array)
    {
        if (body.Count >= 3 && body[^3] is StmtNode { Stmt: Assign { Dst: var next, Value: var increment } } && next != counter && Offset(increment) == (counter, 1)
            && IsBreak(body[^2], array) is { } exit && exit.Counter == next
            && body[^1] is StmtNode { Stmt: Assign { Dst: var copy, Value: var copied } } && copy == counter && Wide(copied) is VarRef { Var: var source } && source == next)
            return (3, exit.Offset, next);
        if (body.Count >= 2 && IsBreak(body[^2], array) is { } stepExit && stepExit.Counter == counter
            && body[^1] is StmtNode { Stmt: Assign { Dst: var stepped, Value: var step } } && stepped == counter && Offset(step) == (counter, 1))
            return (2, stepExit.Offset - 1, null);
        return null;
    }

    private static (Var Counter, long Offset)? IsBreak(Node node, Var array) =>
        node is IfNode { Then: [BreakNode], Else: null or { Count: 0 } } exit ? Exit(exit.Cond, array) : null;

    private static Var? LengthOf(Expr expression) => Wide(expression) is ArrayLength { Array: var array } && Wide(array) is VarRef { Var: var variable } ? variable : null;

    private static (Var Counter, long Offset)? Offset(Expr expression) => Wide(expression) switch
    {
        VarRef { Var: var variable } => (variable, 0),
        Bin { Op: BinOp.Add, A: var left, B: Const constant } when Offset(left) is { } inner => (inner.Counter, inner.Offset + constant.Value),
        Bin { Op: BinOp.Sub, A: var left, B: Const constant } when Offset(left) is { } inner => (inner.Counter, inner.Offset - constant.Value),
        _ => null,
    };

    private static Expr Wide(Expr expression)
    {
        while (true)
        {
            if (expression is Ext { FromBits: >= 32 } extend) expression = extend.A;
            else if (expression is Trunc { Width: >= 32 } truncate) expression = truncate.A;
            else return expression;
        }
    }

    private static void Substitute(List<Node> nodes, Var counter, long offset, Expr replacement, Var? element = null)
    {
        Expr Replace(Expr expression) => ExprUtil.Map(expression, node =>
        {
            if (element is not null) return node is ArrayElem { Array: var array, Index: var index } && Wide(array) is VarRef { Var: var used } && used == element && Offset(index) == (counter, offset) ? replacement : node;
            if (Offset(node) == (counter, offset)) return replacement;
            return node is Ext or Trunc && Wide(node) == replacement ? replacement : node;
        });
        foreach (var node in nodes)
        {
            switch (node)
            {
                case StmtNode stmtNode: stmtNode.Stmt.MapExprs(Replace); break;
                case IfNode ifNode: ifNode.Cond = Replace(ifNode.Cond); break;
                case WhileNode { Cond: { } whileCond } whileNode: whileNode.Cond = Replace(whileCond); break;
                case DoWhileNode doWhileNode: doWhileNode.Cond = Replace(doWhileNode.Cond); break;
                case ForEachNode forEachNode: forEachNode.Collection = Replace(forEachNode.Collection); break;
                case SwitchNode switchNode: switchNode.Value = Replace(switchNode.Value); break;
                case ReturnNode { Value: { } returned } returnNode: returnNode.Value = Replace(returned); break;
                case ThrowNode throwNode: throwNode.Value = Replace(throwNode.Value); break;
            }
            if (element is null) foreach (var nested in Children(node)) Substitute(nested, counter, offset, replacement);
        }
    }

    private static bool OffsetOnly(List<Node> nodes, Var counter, long offset)
    {
        foreach (var node in nodes)
        {
            if (node is ForNode forNode && Count(forNode.Cond, counter) > 0) return false;
            if (Expressions(node).Any(expression => !OffsetOnly(expression, counter, offset))) return false;
            if (Children(node).Any(nested => !OffsetOnly(nested, counter, offset))) return false;
        }
        return true;
    }

    private static bool OffsetOnly(Expr expression, Var counter, long offset)
    {
        if (Offset(expression) is { } found && found.Counter == counter) return found.Offset == offset;
        if (expression is VarRef { Var: var used } && used == counter) return false;
        return ExprUtil.Children(expression).All(child => OffsetOnly(child, counter, offset));
    }

    private static int CountElements(List<Node> nodes, Shape shape)
    {
        int found = 0;
        foreach (var node in nodes)
        {
            foreach (var expression in Expressions(node))
                ExprUtil.Visit(expression, visited => { if (visited is ArrayElem element && IsElement(element, shape)) found++; });
            foreach (var nested in Children(node)) found += CountElements(nested, shape);
        }
        return found;
    }

    private static bool Plain(List<Node> nodes, bool nested)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case LabelNode or GotoNode: return false;
                case ContinueNode when !nested: return false;
                case WhileNode or DoWhileNode or ForNode or ForEachNode:
                    if (Children(node).Any(list => !Plain(list, nested: true))) return false;
                    continue;
            }
            if (Children(node).Any(list => !Plain(list, nested))) return false;
        }
        return true;
    }

    private static bool Defines(List<Node> nodes, Var variable) => Definitions(nodes, variable) > 0;

    private static int Definitions(List<Node> nodes, Var variable)
    {
        int found = 0;
        foreach (var node in nodes)
        {
            if (node is StmtNode { Stmt: var statement } && statement.Defs().Contains(variable)) found++;
            if (node is ForEachNode { Item: var item } && item == variable) found++;
            foreach (var nested in Children(node)) found += Definitions(nested, variable);
        }
        return found;
    }

    private static int Count(List<Node> nodes, Var variable)
    {
        int found = 0;
        foreach (var node in nodes)
        {
            foreach (var expression in Expressions(node)) found += Count(expression, variable);
            if (node is StmtNode { Stmt: var statement } && statement.Defs().Contains(variable)) found++;
            if (node is ForEachNode { Item: var item } && item == variable) found++;
            foreach (var nested in Children(node)) found += Count(nested, variable);
        }
        return found;
    }

    private static int Count(Expr expression, Var variable)
    {
        int found = 0;
        ExprUtil.Visit(expression, node => { if (node is VarRef { Var: var used } && used == variable) found++; });
        return found;
    }

    private static IEnumerable<Expr> Expressions(Node node)
    {
        switch (node)
        {
            case StmtNode stmtNode: foreach (var operand in stmtNode.Stmt.Operands()) yield return operand; break;
            case IfNode ifNode: yield return ifNode.Cond; break;
            case WhileNode { Cond: { } whileCond }: yield return whileCond; break;
            case DoWhileNode doWhileNode: yield return doWhileNode.Cond; break;
            case ForNode forNode: yield return forNode.Cond; break;
            case ForEachNode forEachNode: yield return forEachNode.Collection; break;
            case SwitchNode switchNode: yield return switchNode.Value; break;
            case ReturnNode { Value: { } returned }: yield return returned; break;
            case ThrowNode throwNode: yield return throwNode.Value; break;
        }
    }

    private static IEnumerable<List<Node>> Children(Node node)
    {
        switch (node)
        {
            case IfNode ifNode: yield return ifNode.Then; if (ifNode.Else is not null) yield return ifNode.Else; break;
            case WhileNode whileNode: yield return whileNode.Body; break;
            case DoWhileNode doWhileNode: yield return doWhileNode.Body; break;
            case ForNode forNode: yield return forNode.Init; yield return forNode.Step; yield return forNode.Body; break;
            case ForEachNode forEachNode: yield return forEachNode.Body; break;
            case SwitchNode switchNode:
                foreach (var switchCase in switchNode.Cases) yield return switchCase.Body;
                if (switchNode.Default is not null) yield return switchNode.Default;
                break;
            case TryNode tryNode: yield return tryNode.Body; yield return tryNode.Handler; break;
        }
    }
}
