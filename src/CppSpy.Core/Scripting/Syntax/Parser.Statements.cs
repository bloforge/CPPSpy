namespace CppSpy.Core.Scripting.Syntax;

internal sealed partial class Parser
{
    private Block ParseBlock()
    {
        int start = _current.Start;
        Expect("{");
        var statements = new List<Statement>();
        while (!AtEnd && !Is("}"))
        {
            int before = _current.Start;
            statements.Add(ParseStatement());
            if (_current.Start == before) Advance();
        }
        Expect("}");
        return new Block(SpanFrom(start), statements);
    }

    private Statement ParseStatement()
    {
        int start = _current.Start;
        if (TooDeep()) return new EmptyStatement(new TextSpan(start, 0));
        if (Is("{")) return ParseBlock();
        if (Accept(";")) return new EmptyStatement(SpanFrom(start));
        if (_current.Kind == TokenKind.Keyword && ParseKeywordStatement(start) is { } keywordStatement) return keywordStatement;
        if (IsIdentifier && PeekIs(":")) return ParseLabeledStatement(start);
        if (Is("const") || IsLocalDeclarationStart())
        {
            LocalDeclaration declaration = ParseLocalDeclaration(start);
            Expect(";");
            return declaration;
        }
        return ParseExpressionStatement(start);
    }

    private Statement? ParseKeywordStatement(int start)
    {
        switch (_current.Text)
        {
            case "if": return ParseIf(start);
            case "while": return ParseWhile(start);
            case "do": return ParseDoWhile(start);
            case "for": return ParseFor(start);
            case "foreach": return ParseForEach(start);
            case "switch": return ParseSwitch(start);
            case "try": return ParseTry(start);
            case "break":
                Advance();
                Expect(";");
                return new BreakStatement(SpanFrom(start));
            case "continue":
                Advance();
                Expect(";");
                return new ContinueStatement(SpanFrom(start));
            case "return":
                Advance();
                Expression? returnValue = Is(";") ? null : ParseExpression();
                Expect(";");
                return new ReturnStatement(SpanFrom(start), returnValue);
            case "throw":
                Advance();
                Expression? thrown = Is(";") ? null : ParseExpression();
                Expect(";");
                return new ThrowStatement(SpanFrom(start), thrown);
            case "goto":
                return ParseGoto(start);
            case "else":
                Error(DiagnosticCodes.ExpectedStatementAfterElse, "unexpected 'else' without 'if'", CurrentSpan());
                Advance();
                return new EmptyStatement(SpanFrom(start));
            case "lock":
                return ParseLock(start);
            case "using":
                return ParseUsing(start);
            case "fixed" or "unsafe" or "checked" or "unchecked":
                return ParseUnsupportedStatement(start);
            default:
                return null;
        }
    }

    private Statement ParseUnsupportedStatement(int start)
    {
        string keyword = Advance().Text;
        Error(DiagnosticCodes.NotSupported, $"not supported: {keyword} statements", new TextSpan(start, _previous.End - start));
        if (Is("(")) SkipBalanced("(", ")");
        if (Is("{")) ParseBlock();
        else if (!AtEnd && !Is("}")) ParseStatement();
        return new EmptyStatement(SpanFrom(start));
    }

    private LockStatement ParseLock(int start)
    {
        Advance();
        Expect("(");
        Expression target = ParseExpression();
        Expect(")");
        Statement body = ParseStatement();
        return new LockStatement(SpanFrom(start), target, body);
    }

    private UsingStatement ParseUsing(int start)
    {
        Advance();
        Expect("(");
        LocalDeclaration? declaration = null;
        Expression? resource = null;
        if (Is("const") || IsLocalDeclarationStart()) declaration = ParseLocalDeclaration(_current.Start);
        else resource = ParseExpression();
        Expect(")");
        Statement body = ParseStatement();
        return new UsingStatement(SpanFrom(start), declaration, resource, body);
    }

    private IfStatement ParseIf(int start)
    {
        Advance();
        Expect("(");
        Expression condition = ParseExpression();
        Expect(")");
        Statement thenStatement = ParseStatement();
        Statement? elseStatement = Accept("else") ? ParseStatement() : null;
        return new IfStatement(SpanFrom(start), condition, thenStatement, elseStatement);
    }

    private WhileStatement ParseWhile(int start)
    {
        Advance();
        Expect("(");
        Expression condition = ParseExpression();
        Expect(")");
        Statement body = ParseStatement();
        return new WhileStatement(SpanFrom(start), condition, body);
    }

    private DoWhileStatement ParseDoWhile(int start)
    {
        Advance();
        Statement body = ParseStatement();
        Expect("while");
        Expect("(");
        Expression condition = ParseExpression();
        Expect(")");
        Expect(";");
        return new DoWhileStatement(SpanFrom(start), body, condition);
    }

    private ForStatement ParseFor(int start)
    {
        Advance();
        Expect("(");
        var initializers = new List<Statement>();
        if (!Is(";"))
        {
            if (Is("const") || IsLocalDeclarationStart())
            {
                initializers.Add(ParseLocalDeclaration(_current.Start));
            }
            else
            {
                do
                {
                    int expressionStart = _current.Start;
                    Expression initializer = ParseExpression();
                    initializers.Add(new ExpressionStatement(SpanFrom(expressionStart), initializer));
                }
                while (Accept(","));
            }
        }
        Expect(";");
        Expression? condition = Is(";") ? null : ParseExpression();
        Expect(";");
        var iterators = new List<Expression>();
        if (!Is(")"))
        {
            do
            {
                iterators.Add(ParseExpression());
            }
            while (Accept(","));
        }
        Expect(")");
        Statement body = ParseStatement();
        return new ForStatement(SpanFrom(start), initializers, condition, iterators, body);
    }

    private ForEachStatement ParseForEach(int start)
    {
        Advance();
        Expect("(");
        TypeSyntax? type = ParseType();
        if (type is not null && IsVarType(type)) type = null;
        string name = ExpectIdentifier();
        Expect("in");
        Expression collection = ParseExpression();
        Expect(")");
        Statement body = ParseStatement();
        return new ForEachStatement(SpanFrom(start), type, name, collection, body);
    }

    private SwitchStatement ParseSwitch(int start)
    {
        Advance();
        Expect("(");
        Expression governing = ParseExpression();
        Expect(")");
        var sections = new List<SwitchSection>();
        if (Expect("{"))
        {
            while (!AtEnd && !Is("}"))
            {
                int before = _current.Start;
                sections.Add(ParseSwitchSection());
                if (_current.Start == before) Advance();
            }
            Expect("}");
        }
        return new SwitchStatement(SpanFrom(start), governing, sections);
    }

    private SwitchSection ParseSwitchSection()
    {
        int start = _current.Start;
        var labels = new List<SwitchLabel>();
        while (IsSwitchLabelStart())
        {
            int labelStart = _current.Start;
            if (Accept("default"))
            {
                labels.Add(new DefaultLabel(SpanFrom(labelStart)));
            }
            else
            {
                Advance();
                Expression value = ParseExpression();
                labels.Add(new CaseLabel(SpanFrom(labelStart), value));
            }
            Expect(":");
        }
        if (labels.Count == 0) Error(DiagnosticCodes.ExpectedToken, "expected 'case' or 'default'", CurrentSpan());
        var statements = new List<Statement>();
        while (!AtEnd && !Is("}") && !IsSwitchLabelStart())
        {
            int before = _current.Start;
            statements.Add(ParseStatement());
            if (_current.Start == before) Advance();
        }
        return new SwitchSection(SpanFrom(start), labels, statements);
    }

    private bool IsSwitchLabelStart() => Is("case") || (Is("default") && PeekIs(":"));

    private TryStatement ParseTry(int start)
    {
        Advance();
        Block body = ParseBlock();
        var catches = new List<CatchClause>();
        while (Is("catch")) catches.Add(ParseCatch());
        Block? finallyBlock = Accept("finally") ? ParseBlock() : null;
        if (catches.Count == 0 && finallyBlock is null)
        {
            Error(DiagnosticCodes.MissingTryBody, "expected catch or finally", AfterPrevious());
        }
        return new TryStatement(SpanFrom(start), body, catches, finallyBlock);
    }

    private CatchClause ParseCatch()
    {
        int start = Advance().Start;
        TypeSyntax? type = null;
        string? name = null;
        if (Accept("("))
        {
            type = ParseType();
            if (IsIdentifier) name = Advance().Text;
            Expect(")");
        }
        Block body = ParseBlock();
        return new CatchClause(SpanFrom(start), type, name, body);
    }

    private GotoStatement ParseGoto(int start)
    {
        Advance();
        string label = ExpectIdentifier();
        Expect(";");
        return new GotoStatement(SpanFrom(start), label);
    }

    private LabeledStatement ParseLabeledStatement(int start)
    {
        string label = Advance().Text;
        Advance();
        Statement statement = ParseStatement();
        return new LabeledStatement(SpanFrom(start), label, statement);
    }

    private LocalDeclaration ParseLocalDeclaration(int start)
    {
        bool isConst = Accept("const");
        TypeSyntax? type = ParseType();
        if (type is not null && IsVarType(type)) type = null;
        var variables = new List<VariableDeclarator>();
        do
        {
            int variableStart = _current.Start;
            string name = ExpectIdentifier();
            Expression? initializer = Accept("=") ? ParseVariableInitializer() : null;
            variables.Add(new VariableDeclarator(SpanFrom(variableStart), name, initializer));
        }
        while (Accept(","));
        return new LocalDeclaration(SpanFrom(start), isConst, type, variables);
    }

    private Expression ParseVariableInitializer() => Is("{") ? ParseInitializer() : ParseExpression();

    private bool IsLocalDeclarationStart()
    {
        if (IsPredefinedKeyword()) return !PeekIs(".");
        if (!IsIdentifier) return false;
        Snapshot snapshot = Save();
        bool isDeclaration = TryParseTypeQuietly(out _) && IsIdentifier && (PeekIs("=") || PeekIs(";") || PeekIs(","));
        Restore(snapshot);
        return isDeclaration;
    }

    private Statement ParseExpressionStatement(int start)
    {
        Expression expression = ParseExpression();
        if (!IsStatementExpression(expression) && expression is not NameExpression { Name: "" })
        {
            Error(DiagnosticCodes.InvalidStatement, "only assignment, call, increment, decrement and object creation can be used as a statement", expression.Span);
        }
        Expect(";");
        return new ExpressionStatement(SpanFrom(start), expression);
    }

    private static bool IsStatementExpression(Expression expression) => expression switch
    {
        AssignmentExpression or InvocationExpression or ObjectCreationExpression or PostfixExpression => true,
        PrefixExpression { Operator: "++" or "--" } => true,
        _ => false,
    };
}
