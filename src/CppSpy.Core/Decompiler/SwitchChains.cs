namespace CppSpy.Core.Decompiler;

internal static class SwitchChains
{
    private const int MinCases = 3;

    public static void Fold(List<Node> body, Func<CallExpr, bool> isStringEquality) => Visit(body, isStringEquality);

    private static void Visit(List<Node> nodes, Func<CallExpr, bool> isStringEquality)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i] is IfNode ifNode && TryFold(ifNode, isStringEquality) is { } replacement) nodes[i] = replacement;
            foreach (var child in NodeTree.Children(nodes[i])) Visit(child, isStringEquality);
        }
    }

    private static SwitchNode? TryFold(IfNode first, Func<CallExpr, bool> isStringEquality)
    {
        if (Match(first.Cond, isStringEquality) is not { } head) return null;
        var cases = new List<SwitchCase>();
        var keys = new HashSet<string>();
        var current = first;
        List<Node>? defaultNodes;
        while (true)
        {
            if (Match(current.Cond, isStringEquality) is not { } test || !SameSubject(test.Subject, head.Subject)) return null;
            if (!keys.Add(test.Key) || HasJump(current.Then)) return null;
            var body = new List<Node>(current.Then);
            if (!EndsFlow(body)) body.Add(new BreakNode());
            cases.Add(test.Text is null ? new SwitchCase([test.Number], body) : new SwitchCase([], body, [test.Text]));
            if (current.Else is { Count: 1 } && current.Else[0] is IfNode next && Match(next.Cond, isStringEquality) is { } nextTest && SameSubject(nextTest.Subject, head.Subject))
            {
                current = next;
                continue;
            }
            defaultNodes = current.Else;
            break;
        }
        if (cases.Count < MinCases || defaultNodes is not null && HasJump(defaultNodes)) return null;
        return new SwitchNode(head.Subject, cases, DefaultSection(defaultNodes));
    }

    private static List<Node>? DefaultSection(List<Node>? nodes)
    {
        if (nodes is not { Count: > 0 }) return null;
        var section = new List<Node>(nodes);
        if (!EndsFlow(section)) section.Add(new BreakNode());
        return section;
    }

    private static Test? Match(Expr cond, Func<CallExpr, bool> isStringEquality) => cond switch
    {
        Cmp { Cc: Cc.Eq, A: VarRef subject, B: Const constant } => new Test(subject, constant.Value, null),
        Cmp { Cc: Cc.Ne, B: Const { Value: 0 }, A: var compared } when StringEquality(BoolValue(compared), isStringEquality, out var subject, out var text) => new Test(subject, 0, text),
        _ => null,
    };

    private static Expr BoolValue(Expr expression) => expression is Bin { Op: BinOp.And, B: Const { Value: 1 } } masked ? masked.A : expression;

    private static bool StringEquality(Expr expression, Func<CallExpr, bool> isStringEquality, out Expr subject, out string text)
    {
        subject = null!;
        text = "";
        if (expression is not CallExpr { Args.Count: 2 } call || !isStringEquality(call) || call.Args[0] is not VarRef variable || call.Args[1] is not StringLit literal) return false;
        subject = variable;
        text = literal.Value;
        return true;
    }

    private static bool SameSubject(Expr first, Expr second) => first is VarRef a && second is VarRef b && a.Var == b.Var;

    private static bool HasJump(List<Node> nodes) =>
        nodes.Any(node => node is BreakNode or GotoNode or LabelNode || NodeTree.Children(node).Any(child => HasJump(child)));

    private static bool EndsFlow(List<Node> nodes) =>
        nodes.Count > 0 && (nodes[^1] is ReturnNode or ThrowNode or RethrowNode or BreakNode or ContinueNode or GotoNode);

    private sealed record Test(Expr Subject, long Number, string? Text)
    {
        public string Key => Text is null ? "n:" + Number : "s:" + Text;
    }
}
