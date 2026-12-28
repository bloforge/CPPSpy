namespace CppSpy.Core.Decompiler;

public sealed partial class BodyEmitter
{
    private void WriteTypedCatch(TryNode tryNode)
    {
        var handler = tryNode.Handler;
        var type = _p.TypeTable.Get(tryNode.CatchType);
        var caught = handler is [StmtNode { Stmt: Assign { Value: Intrinsic { Name: Lifter.ExceptionName } } assign }, ..] && _declaresHere.Contains(assign) && !_declared.Contains(assign.Dst) ? assign : null;
        if (caught is null && _m.ToCs(type).Name == "object")
        {
            _sb.Line("catch");
            WriteBlock(handler);
            return;
        }
        _sb.Write("catch (");
        if (_m.ToCs(type).Name == "object") _sb.Write("global::System.Exception");
        else WriteTypeRef(type);
        if (caught is not null)
        {
            _declared.Add(caught.Dst);
            _sb.Write(" ");
            WriteVariable(caught.Dst);
            handler = handler.Skip(1).ToList();
        }
        _sb.Line(")");
        WriteBlock(handler);
    }
}
