namespace CppSpy.Core.Decompiler;

internal static class TrailingReturns
{
    public static void Fold(List<Node> body)
    {
        if (body.Count > 0 && body[^1] is ReturnNode { Value: null }) body.RemoveAt(body.Count - 1);
        for (int i = 0; i < body.Count - 1; i++)
        {
            if (body[i] is not IfNode { Else: null } ifNode || !EndsWithVoidReturn(ifNode.Then)) continue;
            var rest = body.GetRange(i + 1, body.Count - i - 1);
            if (HasJump(ifNode.Then) || HasJump(rest)) continue;
            body.RemoveRange(i + 1, rest.Count);
            ifNode.Then.RemoveAt(ifNode.Then.Count - 1);
            ifNode.Else = rest;
            Fold(rest);
            return;
        }
    }

    private static bool EndsWithVoidReturn(List<Node> nodes) => nodes.Count > 0 && nodes[^1] is ReturnNode { Value: null };

    private static bool HasJump(List<Node> nodes)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case GotoNode or LabelNode: return true;
                case IfNode ifNode: if (HasJump(ifNode.Then) || (ifNode.Else is not null && HasJump(ifNode.Else))) return true; break;
                case WhileNode whileNode: if (HasJump(whileNode.Body)) return true; break;
                case ForEachNode forEachNode: if (HasJump(forEachNode.Body)) return true; break;
                case DoWhileNode doWhileNode: if (HasJump(doWhileNode.Body)) return true; break;
                case ForNode forNode: if (HasJump(forNode.Init) || HasJump(forNode.Step) || HasJump(forNode.Body)) return true; break;
                case SwitchNode switchNode:
                    foreach (var switchCase in switchNode.Cases) if (HasJump(switchCase.Body)) return true;
                    if (switchNode.Default is not null && HasJump(switchNode.Default)) return true;
                    break;
                case TryNode tryNode: if (HasJump(tryNode.Body) || HasJump(tryNode.Handler)) return true; break;
            }
        }
        return false;
    }
}
