using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundBlock BindBlock(Block block)
    {
        PushScope();
        var statements = new List<BoundStatement>();
        foreach (var statement in block.Statements) BindStatementInto(statement, statements);
        PopScope();
        return new BoundBlock(statements);
    }

    private BoundStatement BindEmbedded(Statement statement)
    {
        var statements = new List<BoundStatement>();
        PushScope();
        BindStatementInto(statement, statements);
        PopScope();
        return statements.Count == 1 ? statements[0] : new BoundBlock(statements);
    }

    private void BindStatementInto(Statement statement, List<BoundStatement> output)
    {
        switch (statement)
        {
            case Block block:
                output.Add(BindBlock(block));
                break;
            case LocalDeclaration local:
                BindLocal(local, output);
                break;
            case ExpressionStatement expression:
                BindExpressionStatement(expression, output);
                break;
            case IfStatement branch:
                output.Add(new BoundIf(BindCondition(branch.Condition), BindEmbedded(branch.ThenStatement), branch.ElseStatement is null ? null : BindEmbedded(branch.ElseStatement)));
                break;
            case WhileStatement loop:
                output.Add(BindLoop(id => new BoundWhile(id, BindCondition(loop.Condition), BindEmbedded(loop.Body))));
                break;
            case DoWhileStatement loop:
                output.Add(BindLoop(id => new BoundDoWhile(id, BindEmbedded(loop.Body), BindCondition(loop.Condition))));
                break;
            case ForStatement loop:
                output.Add(BindFor(loop));
                break;
            case ForEachStatement loop:
                BindForEach(loop, output);
                break;
            case SwitchStatement switchStatement:
                if (BindSwitch(switchStatement) is { } bound) output.Add(bound);
                break;
            case BreakStatement breakStatement:
                BindJump(breakStatement.Span, output, isBreak: true);
                break;
            case ContinueStatement continueStatement:
                BindJump(continueStatement.Span, output, isBreak: false);
                break;
            case ReturnStatement returnStatement:
                BindReturn(returnStatement, output);
                break;
            case ThrowStatement throwStatement:
                BindThrow(throwStatement, output);
                break;
            case TryStatement tryStatement:
                output.Add(BindTry(tryStatement));
                break;
            case LockStatement lockStatement:
                BindLock(lockStatement, output);
                break;
            case UsingStatement usingStatement:
                BindUsing(usingStatement, output);
                break;
            case EmptyStatement:
                break;
            default:
                Unsupported(statement.Span, "this statement is not supported in scripts yet");
                break;
        }
    }

    private void BindLock(LockStatement statement, List<BoundStatement> output)
    {
        Warning("SC0008", statement.Span, "lock runs its body without a monitor in scripts yet");
        if (BindValue(statement.Target) is { } target) output.Add(new BoundExpressionStatement(target));
        output.Add(BindEmbedded(statement.Body));
    }

    private void BindUsing(UsingStatement statement, List<BoundStatement> output)
    {
        PushScope();
        var outer = new List<BoundStatement>();
        BoundVariable? resource = null;
        if (statement.Declaration is { } declaration)
        {
            if (declaration.Variables.Count != 1)
            {
                Unsupported(declaration.Span, "using takes one resource in scripts yet");
                PopScope();
                return;
            }
            BindLocal(declaration, outer);
            resource = FindLocal(declaration.Variables[0].Name);
        }
        else if (statement.Resource is { } expression && BindValue(expression) is { } value)
        {
            resource = new BoundVariable(NextId(), "resource", value.Type, VariableKind.Local, -1);
            _body!.Locals.Add(resource);
            outer.Add(new BoundLocalDeclaration(resource, value));
        }
        var body = BindEmbedded(statement.Body);
        if (resource is not null && DisposeStatement(resource, statement.Span) is { } dispose)
            outer.Add(new BoundTry(new BoundBlock(new[] { body }), Array.Empty<BoundCatch>(), new BoundBlock(new[] { dispose })));
        else outer.Add(body);
        PopScope();
        output.Add(new BoundBlock(outer));
    }

    private BoundStatement? DisposeStatement(BoundVariable resource, TextSpan span)
    {
        if (!resource.Type.IsReference)
        {
            Unsupported(span, "using needs a reference type in scripts yet");
            return null;
        }
        var candidates = ScriptClassOf(resource.Type) is { } owner
            ? DeclaredMethods(owner, "Dispose")
            : _symbols.ClassRefOf(resource.Type) is { } reference ? _symbols.MethodsNamed(reference, "Dispose") : Array.Empty<MethodSymbol>();
        var dispose = candidates.FirstOrDefault(m => !m.IsStatic && m.ParameterTypes.Count == 0);
        if (dispose is null)
        {
            Error("CS1674", span, $"{resource.Type.Name} does not implement IDisposable");
            return null;
        }
        var receiver = new BoundVariableAccess(resource);
        var call = new BoundCall(receiver, dispose, Array.Empty<BoundExpression>(), CallKindFor(dispose, false));
        var notNull = new BoundBinary(BinaryOp.ReferenceNotEqual, receiver, new BoundLiteral(CsTypes.Null, null), CsTypes.Bool);
        return new BoundIf(notNull, new BoundExpressionStatement(call), null);
    }

    private BoundStatement BindLoop(Func<int, BoundStatement> build)
    {
        int id = NextId();
        _body!.Loops.Add(new LoopFrame(id, false));
        var result = build(id);
        _body.Loops.RemoveAt(_body.Loops.Count - 1);
        return result;
    }

    private BoundExpression BindCondition(Expression condition)
    {
        var value = BindValue(condition);
        if (value is null) return new BoundLiteral(CsTypes.Bool, false);
        return ConvertTo(value, CsTypes.Bool, condition.Span) ?? new BoundLiteral(CsTypes.Bool, false);
    }

    private BoundStatement BindFor(ForStatement loop)
    {
        PushScope();
        var initializers = new List<BoundStatement>();
        foreach (var initializer in loop.Initializers) BindStatementInto(initializer, initializers);
        var result = BindLoop(id =>
        {
            var condition = loop.Condition is null ? null : BindCondition(loop.Condition);
            var iterators = new List<BoundExpression>();
            foreach (var iterator in loop.Iterators)
                if (BindValue(iterator) is { } bound) iterators.Add(bound);
            return new BoundFor(id, initializers, condition, iterators, BindEmbedded(loop.Body));
        });
        PopScope();
        return result;
    }

    private void BindExpressionStatement(ExpressionStatement statement, List<BoundStatement> output)
    {
        var expression = statement.Expression;
        if (expression is AssignmentExpression { Operator: "=", Target: NameExpression { Name: "_" } } discard && FindLocal("_") is null)
        {
            if (BindValue(discard.Value) is { } discarded) output.Add(new BoundExpressionStatement(discarded));
            return;
        }
        if (expression is not (AssignmentExpression or InvocationExpression or PrefixExpression { Operator: "++" or "--" } or PostfixExpression or ObjectCreationExpression))
        {
            if (_cursor is not null) BindValue(expression);
            Error("CS0201", statement.Span, "only assignments, calls, increments, decrements and object creation can be used as a statement");
            return;
        }
        if (BindValue(expression) is { } bound) output.Add(new BoundExpressionStatement(bound));
    }

    private void BindLocal(LocalDeclaration local, List<BoundStatement> output)
    {
        if (local.IsConst)
        {
            BindConstLocal(local);
            return;
        }
        CsType? declared = local.Type is null ? null : ResolveType(local.Type);
        if (local.Type is not null && declared is null) return;
        foreach (var declarator in local.Variables)
        {
            var (initializer, type) = BindInitializer(declarator, declared);
            if (type is null) continue;
            var variable = new BoundVariable(NextId(), declarator.Name, type, VariableKind.Local, -1);
            DeclareLocal(variable, declarator.Span);
            _body!.Locals.Add(variable);
            output.Add(new BoundLocalDeclaration(variable, initializer));
        }
    }

    private void BindConstLocal(LocalDeclaration local)
    {
        if (local.Type is null)
        {
            Error("CS0822", local.Span, "a const local needs a type instead of var");
            return;
        }
        if (ResolveType(local.Type) is not { } type) return;
        foreach (var declarator in local.Variables)
        {
            if (declarator.Initializer is null)
            {
                Error("CS0145", declarator.Span, $"the const local {declarator.Name} needs a value");
                continue;
            }
            if (BindValue(declarator.Initializer, type) is not { } bound || ConvertTo(bound, type, declarator.Initializer.Span) is not { } converted) continue;
            if (converted is not BoundLiteral literal)
            {
                Error("CS0133", declarator.Initializer.Span, $"the value of {declarator.Name} must be a constant");
                continue;
            }
            DeclareLocal(new BoundVariable(NextId(), declarator.Name, type, VariableKind.Local, -1) { Constant = literal }, declarator.Span);
        }
    }

    private (BoundExpression? Initializer, CsType? Type) BindInitializer(VariableDeclarator declarator, CsType? declared)
    {
        if (declarator.Initializer is null)
        {
            if (declared is not null) return (null, declared);
            Error("CS0818", declarator.Span, "an implicitly typed local needs an initializer");
            return (null, null);
        }
        if (declared is null)
        {
            var value = BindValue(declarator.Initializer);
            if (value is null) return (null, null);
            if (value.Type.Kind == CsTypeKind.Null)
            {
                Error("CS0815", declarator.Span, "cannot infer the type of a local from null");
                return (null, null);
            }
            return (value, value.Type);
        }
        var bound = BindValue(declarator.Initializer, declared);
        if (bound is null) return (null, null);
        return (ConvertTo(bound, declared, declarator.Initializer.Span), declared);
    }

    private void BindJump(TextSpan span, List<BoundStatement> output, bool isBreak)
    {
        var loops = _body!.Loops;
        LoopFrame? frame = null;
        foreach (var loop in loops)
            if (isBreak || !loop.IsSwitch) frame = loop;
        if (frame is null)
        {
            Error("CS0139", span, isBreak ? "no enclosing loop or switch for break" : "no enclosing loop for continue");
            return;
        }
        output.Add(isBreak ? new BoundBreak(frame.Value.Id) : new BoundContinue(frame.Value.Id));
    }

    private void BindReturn(ReturnStatement statement, List<BoundStatement> output)
    {
        var returnType = _body!.ReturnType;
        if (statement.Value is null)
        {
            if (returnType.Kind != CsTypeKind.Void) Error("CS0126", statement.Span, $"an object of type {returnType.Name} is required");
            else output.Add(new BoundReturn(null));
            return;
        }
        if (returnType.Kind == CsTypeKind.Void)
        {
            Error("CS0127", statement.Span, "cannot return a value from a void method");
            return;
        }
        var value = BindValue(statement.Value, returnType);
        if (value is null) return;
        if (ConvertTo(value, returnType, statement.Value.Span) is { } converted) output.Add(new BoundReturn(converted));
    }

    private const string Unrecovered = "CPPSpy could not reconstruct";

    private void BindThrow(ThrowStatement statement, List<BoundStatement> output)
    {
        if (statement.Value is null)
        {
            output.Add(new BoundThrow(null));
            return;
        }
        if (statement.Value is ObjectCreationExpression { Arguments: [{ Value: LiteralExpression { Value: string reason } }] } && reason.StartsWith(Unrecovered, StringComparison.Ordinal))
        {
            Error("SC0007", statement.Span, reason);
            return;
        }
        var value = BindValue(statement.Value);
        if (value is null) return;
        if (!value.Type.IsReference)
        {
            Error("CS0155", statement.Value.Span, "only a reference type can be thrown");
            return;
        }
        output.Add(new BoundThrow(value));
    }

    private BoundTry BindTry(TryStatement statement)
    {
        var body = BindBlock(statement.Body);
        var catches = new List<BoundCatch>();
        foreach (var clause in statement.Catches)
        {
            CsType? exceptionType = clause.Type is null ? null : ResolveType(clause.Type);
            PushScope();
            BoundVariable? variable = null;
            if (clause.Name is not null && exceptionType is not null)
            {
                variable = new BoundVariable(NextId(), clause.Name, exceptionType, VariableKind.Local, -1);
                DeclareLocal(variable, clause.Span);
                _body!.Locals.Add(variable);
            }
            var catchBody = BindBlock(clause.Body);
            PopScope();
            catches.Add(new BoundCatch(exceptionType, variable, catchBody));
        }
        var finallyBlock = statement.FinallyBlock is null ? null : BindBlock(statement.FinallyBlock);
        return new BoundTry(body, catches, finallyBlock);
    }

    private BoundSwitch? BindSwitch(SwitchStatement statement)
    {
        var value = BindValue(statement.Governing);
        if (value is null) return null;
        int id = NextId();
        _body!.Loops.Add(new LoopFrame(id, true));
        PushScope();
        var sections = new List<BoundSwitchSection>();
        foreach (var section in statement.Sections)
        {
            var labels = new List<BoundLiteral>();
            bool isDefault = false;
            foreach (var label in section.Labels)
            {
                if (label is DefaultLabel) isDefault = true;
                else if (label is CaseLabel caseLabel && BindConstantLabel(caseLabel.Value, value.Type) is { } literal) labels.Add(literal);
            }
            var statements = new List<BoundStatement>();
            foreach (var inner in section.Statements) BindStatementInto(inner, statements);
            if (statements.Count > 0 && !EndsAbruptly(statements[^1]))
                Error("CS0163", section.Span, "control cannot fall through from one case label to another");
            sections.Add(new BoundSwitchSection(labels, isDefault, statements));
        }
        PopScope();
        _body.Loops.RemoveAt(_body.Loops.Count - 1);
        return new BoundSwitch(id, value, sections);
    }

    private BoundLiteral? BindConstantLabel(Expression expression, CsType switchType)
    {
        var value = BindValue(expression);
        if (value is null) return null;
        if (ConvertTo(value, switchType, expression.Span) is not BoundLiteral literal)
        {
            Error("CS0150", expression.Span, "a constant value is required for a case label");
            return null;
        }
        return literal;
    }


    private void BindForEach(ForEachStatement loop, List<BoundStatement> output)
    {
        var collection = BindValue(loop.Collection);
        if (collection is null) return;
        if (collection.Type.Kind == CsTypeKind.Array && collection.Type.Element is { } element)
            BindArrayForEach(loop, collection, element, output);
        else BindEnumerableForEach(loop, collection, output);
    }

    private static bool EndsAbruptly(BoundStatement statement) => statement switch
    {
        BoundReturn or BoundThrow or BoundBreak or BoundContinue => true,
        BoundBlock block => block.Statements.Count > 0 && EndsAbruptly(block.Statements[^1]),
        BoundIf branch => branch.Else is not null && EndsAbruptly(branch.Then) && EndsAbruptly(branch.Else),
        BoundWhile { Condition: BoundLiteral { Value: true } } => true,
        BoundSwitch sw => sw.Sections.Any(section => section.IsDefault) && sw.Sections.Count > 0 && sw.Sections[^1].Statements.Count > 0 && EndsAbruptly(sw.Sections[^1].Statements[^1]) && !sw.Sections.Any(section => section.Statements.Any(s => HasBreakTo(s, sw.Id))),
        BoundFor { Condition: null } => true,
        BoundTry tryStatement => (EndsAbruptly(tryStatement.Body) && tryStatement.Catches.All(c => EndsAbruptly(c.Body))) || (tryStatement.Finally is not null && EndsAbruptly(tryStatement.Finally)),
        _ => false,
    };

    private static bool HasBreakTo(BoundStatement statement, int id) => statement switch
    {
        BoundBreak breakStatement => breakStatement.TargetId == id,
        BoundBlock block => block.Statements.Any(s => HasBreakTo(s, id)),
        BoundIf branch => HasBreakTo(branch.Then, id) || (branch.Else is not null && HasBreakTo(branch.Else, id)),
        BoundTry tryStatement => HasBreakTo(tryStatement.Body, id) || tryStatement.Catches.Any(c => HasBreakTo(c.Body, id)) || (tryStatement.Finally is not null && HasBreakTo(tryStatement.Finally, id)),
        _ => false,
    };

    private void PushScope() => _body!.Scopes.Add(new Dictionary<string, BoundVariable>(StringComparer.Ordinal));

    private void PopScope() => _body!.Scopes.RemoveAt(_body.Scopes.Count - 1);

    private BoundVariable? FindLocal(string name)
    {
        if (_body is null) return null;
        for (int i = _body.Scopes.Count - 1; i >= 0; i--)
            if (_body.Scopes[i].TryGetValue(name, out var variable)) return variable;
        return null;
    }

    private void DeclareLocal(BoundVariable variable, TextSpan span)
    {
        if (FindLocal(variable.Name) is not null)
        {
            Error("CS0128", span, $"a local named {variable.Name} is already defined in this scope");
            return;
        }
        _body!.Scopes[^1][variable.Name] = variable;
    }
}
