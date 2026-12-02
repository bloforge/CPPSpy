namespace CppSpy.Core.Decompiler;

public abstract class Node { }
public sealed class StmtNode(Stmt stmt) : Node { public Stmt Stmt { get; } = stmt; }
public sealed class IfNode(Expr cond, List<Node> then, List<Node>? @else) : Node
{
    public Expr Cond { get; set; } = cond;
    public List<Node> Then { get; set; } = then;
    public List<Node>? Else { get; set; } = @else;
}
public sealed class WhileNode(Expr? cond, List<Node> body) : Node
{
    public Expr? Cond { get; set; } = cond;
    public List<Node> Body { get; set; } = body;
}

public sealed class ForEachNode(Var item, Expr collection, List<Node> body) : Node
{
    public Var Item { get; } = item;
    public Expr Collection { get; set; } = collection;
    public List<Node> Body { get; set; } = body;
}
public sealed class DoWhileNode(List<Node> body, Expr cond) : Node
{
    public List<Node> Body { get; set; } = body;
    public Expr Cond { get; set; } = cond;
}
public sealed class ForNode(List<Node> init, Expr cond, List<Node> step, List<Node> body) : Node
{
    public List<Node> Init { get; } = init;
    public Expr Cond { get; } = cond;
    public List<Node> Step { get; } = step;
    public List<Node> Body { get; } = body;
}
public sealed class SwitchCase(List<long> values, List<Node> body)
{
    public List<long> Values { get; } = values;
    public List<Node> Body { get; } = body;
}
public sealed class SwitchNode(Expr value, List<SwitchCase> cases, List<Node>? @default) : Node
{
    public Expr Value { get; set; } = value;
    public List<SwitchCase> Cases { get; } = cases;
    public List<Node>? Default { get; } = @default;
}
public sealed class BreakNode : Node { }
public sealed class ContinueNode : Node { }
public sealed class ReturnNode(Expr? value) : Node { public Expr? Value { get; set; } = value; }
public sealed class ThrowNode(Expr value) : Node { public Expr Value { get; set; } = value; }
public sealed class GotoNode(Block target) : Node { public Block Target { get; } = target; }
public sealed class LabelNode(Block target) : Node { public Block Target { get; } = target; }
public sealed class CommentNode(string text) : Node { public string Text { get; } = text; }

public sealed class Structurer
{
    private readonly IrFunction _fn;
    private readonly Cfg _cfg;
    private readonly Dictionary<Block, Block?> _ipdom;
    private readonly Dictionary<Block, HashSet<Block>> _loops;
    private readonly HashSet<Block> _unstructuredLoops = new();
    private readonly HashSet<Block> _emitted = new();
    private readonly HashSet<Block> _labelsUsed = new();
    private readonly Queue<Block> _pending = new();

    private sealed class Ctx
    {
        public Block? BreakTo, ContinueTo;
        public HashSet<Block>? LoopBody;
    }

    public Structurer(IrFunction function)
    {
        _fn = function;
        _cfg = new Cfg(function);
        _ipdom = _cfg.PostDominators();
        _loops = _cfg.Loops();
        foreach (var (header, body) in _loops)
        {
            int exitCount = body
                .SelectMany(loopBlock => loopBlock.Succs)
                .Where(successor => !body.Contains(successor))
                .Distinct()
                .Take(2)
                .Count();
            if (exitCount > 1) _unstructuredLoops.Add(header);
        }
    }

    public List<Node> Run()
    {
        var result = Seq(_fn.Entry, null, new Ctx());

        while (_pending.Count > 0)
        {
            var pendingBlock = _pending.Dequeue();
            if (_emitted.Contains(pendingBlock)) continue;
            result.AddRange(Seq(pendingBlock, null, new Ctx()));
        }
        Cleanup(result);
        RemoveUnusedLabels(result);
        return result;
    }

    private List<Node> Seq(Block start, Block? stop, Ctx context)
    {
        var list = new List<Node>();
        Block? block = start;
        int guard = 0;
        while (block is not null && guard++ < 100000)
        {
            if (block == stop) break;
            if (block == context.ContinueTo) { list.Add(new ContinueNode()); break; }
            if (block == context.BreakTo) { list.Add(new BreakNode()); break; }
            if (_emitted.Contains(block))
            {
                if (IsTinyTerminal(block)) { EmitStatements(block, list, label: false); EmitTerminal(block, list); break; }
                list.Add(new GotoNode(block));
                _labelsUsed.Add(block);
                break;
            }
            if (_loops.ContainsKey(block) && !_unstructuredLoops.Contains(block))
            {
                var (loop, follow) = Loop(block, context);
                list.Add(loop);
                block = follow;
                continue;
            }
            _emitted.Add(block);
            EmitStatements(block, list, label: true);
            switch (block.Term)
            {
                case Jump jump: block = jump.Target; continue;
                case CondJump conditionalJump: block = Branch(block, conditionalJump, stop, context, list); continue;
                case SwitchJump switchJump: block = Switch(block, switchJump, stop, context, list); continue;
                default: EmitTerminal(block, list); block = null; break;
            }
        }
        return list;
    }

    private void EmitStatements(Block block, List<Node> list, bool label)
    {
        if (label) list.Add(new LabelNode(block));
        foreach (var statement in block.Stmts)
        {
            if (statement is Terminator) continue;
            list.Add(new StmtNode(statement));
        }
    }

    private static void EmitTerminal(Block block, List<Node> list)
    {
        switch (block.Term)
        {
            case Return returnStatement: list.Add(new ReturnNode(returnStatement.Value)); break;
            case ThrowStmt throwStatement: list.Add(new ThrowNode(throwStatement.Exception)); break;
            case IndirectJump indirectJump: list.Add(new CommentNode("unresolved indirect jump")); break;
            case Unreachable unreachable when unreachable.Reason is not null && !unreachable.Reason.StartsWith("call does not return", StringComparison.Ordinal): list.Add(new CommentNode(unreachable.Reason)); break;
        }
    }

    private static bool IsTinyTerminal(Block block) =>
        block.Term is Return or ThrowStmt or Unreachable && block.Stmts.Count <= 4 && block.Phis.Count == 0;

    private Block? Branch(Block block, CondJump conditionalJump, Block? stop, Ctx context, List<Node> list)
    {
        Block trueBlock = conditionalJump.IfTrue, falseBlock = conditionalJump.IfFalse;
        _ipdom.TryGetValue(block, out var join);

        if (join is not null && context.LoopBody is not null && !context.LoopBody.Contains(join)) join = null;
        if (join is not null && _emitted.Contains(join)) join = null;

        List<Node> Body(Block target)
        {
            // Loop-control edges must be preserved even when they are also the
            // branch's immediate post-dominator. Otherwise an exit edge can vanish.
            if (target == context.ContinueTo) return new List<Node> { new ContinueNode() };
            if (target == context.BreakTo) return new List<Node> { new BreakNode() };
            if (target == join) return new List<Node>();
            return Seq(target, join ?? stop, context);
        }

        Expr condition = Simplify.Fold(new BoolNot(conditionalJump.Cond));
        var thenBlock = falseBlock;
        var elseBlock = trueBlock;
        var thenNodes = Body(thenBlock);
        var elseNodes = Body(elseBlock);
        bool thenEnds = EndsFlow(thenNodes), elseEnds = EndsFlow(elseNodes);

        if (thenNodes.Count == 0 && elseNodes.Count > 0)
        {
            (thenNodes, elseNodes) = (elseNodes, thenNodes);
            (thenEnds, elseEnds) = (elseEnds, thenEnds);
            condition = Simplify.Fold(new BoolNot(condition));
        }

        if (elseNodes.Count == 0)
        {
            list.Add(new IfNode(condition, thenNodes, null));
        }
        else if (thenEnds && !elseEnds)
        {
            list.Add(new IfNode(condition, thenNodes, null));
            list.AddRange(elseNodes);
        }
        else if (elseEnds && !thenEnds)
        {
            list.Add(new IfNode(Simplify.Fold(new BoolNot(condition)), elseNodes, null));
            list.AddRange(thenNodes);
        }
        else list.Add(new IfNode(condition, thenNodes, elseNodes));

        return join;
    }

    private static bool EndsFlow(List<Node> nodes) =>
        nodes.Count > 0 && nodes[^1] is ReturnNode or ThrowNode or BreakNode or ContinueNode or GotoNode;

    private (Node Loop, Block? Follow) Loop(Block header, Ctx outer)
    {
        var body = _loops[header];
        var exits = new List<Block>();
        foreach (var loopBlock in body)
            foreach (var successor in loopBlock.Succs)
                if (!body.Contains(successor) && !exits.Contains(successor)) exits.Add(successor);
        Block? follow = exits.OrderBy(e => e.Rpo).FirstOrDefault();

        var context = new Ctx { BreakTo = follow, ContinueTo = header, LoopBody = body };

        if (header.Term is CondJump headerJump && (body.Contains(headerJump.IfTrue) != body.Contains(headerJump.IfFalse)) && header.Stmts.Count(s => s is not Terminator) == 0)
        {
            bool trueInside = body.Contains(headerJump.IfTrue);
            var inside = trueInside ? headerJump.IfTrue : headerJump.IfFalse;
            var outside = trueInside ? headerJump.IfFalse : headerJump.IfTrue;
            var condition = trueInside ? headerJump.Cond : Simplify.Fold(new BoolNot(headerJump.Cond));
            _emitted.Add(header);
            context.BreakTo = outside;
            var bodyNodes = Seq(inside, header, context);
            return (new WhileNode(condition, bodyNodes), outside);
        }

        _emitted.Add(header);
        var nodes = new List<Node>();
        EmitStatements(header, nodes, label: false);
        switch (header.Term)
        {
            case Jump jump: nodes.AddRange(Seq(jump.Target, header, context)); break;
            case CondJump conditionalJump:
                {
                    var tail = new List<Node>();
                    var conditionalFollow = Branch(header, conditionalJump, header, context, tail);
                    nodes.AddRange(tail);
                    if (conditionalFollow is not null && conditionalFollow != header) nodes.AddRange(Seq(conditionalFollow, header, context));
                    break;
                }
            case SwitchJump switchJump:
                {
                    var tail = new List<Node>();
                    var switchFollow = Switch(header, switchJump, header, context, tail);
                    nodes.AddRange(tail);
                    if (switchFollow is not null && switchFollow != header) nodes.AddRange(Seq(switchFollow, header, context));
                    break;
                }
            default: EmitTerminal(header, nodes); break;
        }
        return (new WhileNode(null, nodes), follow);
    }

    private Block? Switch(Block block, SwitchJump switchJump, Block? stop, Ctx context, List<Node> list)
    {
        _ipdom.TryGetValue(block, out var join);
        if (join is not null && (_emitted.Contains(join) || (context.LoopBody is not null && !context.LoopBody.Contains(join)))) join = null;

        var inner = new Ctx { BreakTo = join, ContinueTo = context.ContinueTo, LoopBody = context.LoopBody };
        var groups = new List<(Block Target, List<long> Values)>();
        for (int i = 0; i < switchJump.Cases.Count; i++)
        {
            var target = switchJump.Cases[i];
            if (target == switchJump.Default) continue;
            var group = groups.FirstOrDefault(x => x.Target == target);
            if (group.Values is null) groups.Add((target, new List<long> { i }));
            else group.Values.Add(i);
        }

        var cases = new List<SwitchCase>();
        foreach (var (target, values) in groups)
        {
            var body = target == join ? new List<Node>() : Seq(target, join ?? stop, inner);
            if (!EndsFlow(body)) body.Add(new BreakNode());
            cases.Add(new SwitchCase(values, body));
        }
        List<Node>? defaultNodes = null;
        if (switchJump.Default != join)
        {
            defaultNodes = Seq(switchJump.Default, join ?? stop, inner);
            if (!EndsFlow(defaultNodes)) defaultNodes.Add(new BreakNode());
        }
        list.Add(new SwitchNode(switchJump.Value, cases, defaultNodes));
        return join;
    }

    private static void Cleanup(List<Node> nodes)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case IfNode ifNode:
                    Cleanup(ifNode.Then);
                    if (ifNode.Else is not null)
                    {
                        Cleanup(ifNode.Else);
                        if (ifNode.Else.Count == 0) ifNode.Else = null;
                    }
                    break;
                case WhileNode whileNode:
                    Cleanup(whileNode.Body);
                    TrimTrailingContinue(whileNode.Body);

                    if (whileNode.Cond is null && whileNode.Body.Count > 0 && whileNode.Body[^1] is IfNode { Else: null } lastNode && lastNode.Then.Count == 1 && lastNode.Then[0] is BreakNode && !ContainsLoopControl(whileNode.Body.Take(whileNode.Body.Count - 1)))
                    {
                        nodes[i] = new DoWhileNode(whileNode.Body.Take(whileNode.Body.Count - 1).ToList(), Simplify.Fold(new BoolNot(lastNode.Cond)));
                    }
                    break;
                case SwitchNode switchNode:
                    foreach (var switchCase in switchNode.Cases) Cleanup(switchCase.Body);
                    if (switchNode.Default is not null) Cleanup(switchNode.Default);
                    break;
            }
        }

        for (int i = 1; i < nodes.Count; i++)
        {
            if (nodes[i] is WhileNode { Cond: { } condition } whileLoop && whileLoop.Body.Count >= 2 && nodes[i - 1] is StmtNode { Stmt: Assign initializer } && whileLoop.Body[^1] is StmtNode { Stmt: Assign stepAssign }
                && stepAssign.Dst == initializer.Dst && !ContainsLoopControl(whileLoop.Body.Take(whileLoop.Body.Count - 1), considerContinue: true) && MentionsVar(condition, initializer.Dst))
            {
                var body = whileLoop.Body.Take(whileLoop.Body.Count - 1).ToList();
                nodes[i - 1] = new ForNode(new List<Node> { nodes[i - 1] }, condition, new List<Node> { whileLoop.Body[^1] }, body);
                nodes.RemoveAt(i);
                i--;
            }
        }
    }

    private static bool MentionsVar(Expr expression, Var variable)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is VarRef reference && reference.Var == variable) found = true; });
        return found;
    }

    private static bool ContainsLoopControl(IEnumerable<Node> nodes, bool considerContinue = false)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case BreakNode: return true;
                case ContinueNode when considerContinue: return true;
                case IfNode ifNode when ContainsLoopControl(ifNode.Then, considerContinue) || (ifNode.Else is not null && ContainsLoopControl(ifNode.Else, considerContinue)): return true;
                case SwitchNode: break;
            }
        }
        return false;
    }

    private static void TrimTrailingContinue(List<Node> body)
    {
        if (body.Count == 0) return;
        switch (body[^1])
        {
            case ContinueNode: body.RemoveAt(body.Count - 1); TrimTrailingContinue(body); break;
            case IfNode ifNode:
                TrimTrailingContinue(ifNode.Then);
                if (ifNode.Else is not null)
                {
                    TrimTrailingContinue(ifNode.Else);
                    if (ifNode.Else.Count == 0) ifNode.Else = null;
                }
                break;
        }
    }

    private void RemoveUnusedLabels(List<Node> nodes)
    {
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            switch (nodes[i])
            {
                case LabelNode labelNode when !_labelsUsed.Contains(labelNode.Target): nodes.RemoveAt(i); break;
                case IfNode ifNode: RemoveUnusedLabels(ifNode.Then); if (ifNode.Else is not null) RemoveUnusedLabels(ifNode.Else); break;
                case WhileNode whileNode: RemoveUnusedLabels(whileNode.Body); break;
                case DoWhileNode doWhileNode: RemoveUnusedLabels(doWhileNode.Body); break;
                case ForNode forNode: RemoveUnusedLabels(forNode.Body); break;
                case SwitchNode switchNode:
                    foreach (var switchCase in switchNode.Cases) RemoveUnusedLabels(switchCase.Body);
                    if (switchNode.Default is not null) RemoveUnusedLabels(switchNode.Default);
                    break;
            }
        }
    }
}
