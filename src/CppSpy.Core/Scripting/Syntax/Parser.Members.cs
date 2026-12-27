namespace CppSpy.Core.Scripting.Syntax;

internal sealed partial class Parser
{
    private void ParseMember(string className, List<MemberDeclaration> members)
    {
        if (TooDeep()) return;
        int start = _current.Start;
        List<string> attributes = ParseAttributeNames();
        int first = members.Count;
        ParseMemberBody(start, className, members);
        for (int i = first; i < members.Count; i++) members[i] = members[i] with { Attributes = attributes };
    }

    private void ParseMemberBody(int start, string className, List<MemberDeclaration> members)
    {
        if (Accept(";")) return;
        List<string> modifiers = ParseModifiers();
        if (IsTypeKeyword())
        {
            members.Add(ParseTypeDeclaration(start, modifiers));
            return;
        }
        if (Is("event"))
        {
            members.Add(ParseEvent(start, modifiers));
            return;
        }
        if (Is("~") || Is("operator") || ((Is("implicit") || Is("explicit")) && PeekIs("operator")))
        {
            NotSupported("operators and finalizers");
            SkipMember();
            return;
        }
        if (IsIdentifier && PeekIs("("))
        {
            members.Add(ParseConstructor(start, modifiers));
            return;
        }
        TypeSyntax type = ParseType();
        if (Is("this"))
        {
            members.Add(ParseIndexer(start, modifiers, type));
            return;
        }
        int nameStart = _current.Start;
        string name = ParseMemberName();
        if (Is("(") || Is("<"))
        {
            members.Add(ParseMethod(start, modifiers, type, name));
        }
        else if (Is("{"))
        {
            members.Add(ParseProperty(start, modifiers, type, name));
        }
        else if (Is("=>"))
        {
            Block body = ParseExpressionBody(false);
            members.Add(new PropertyDeclaration(SpanFrom(start), modifiers, type, name, [new Accessor(body.Span, "get", [], body)]));
        }
        else
        {
            members.Add(ParseField(start, modifiers, type, nameStart, name));
        }
    }

    private string ParseMemberName()
    {
        string name = ExpectIdentifier();
        while (true)
        {
            if (Is(".") && PeekIsIdentifier())
            {
                Advance();
                name = $"{name}.{Advance().Text}";
            }
            else if (Is("<") && TryParseExplicitTypeArguments() is { } arguments)
            {
                name += arguments;
            }
            else return name;
        }
    }

    private string? TryParseExplicitTypeArguments()
    {
        Snapshot snapshot = Save();
        int start = _current.Start;
        ParseTypeArguments();
        if (_diagnostics.Count == snapshot.Diagnostics && Is(".")) return _text[start.._previous.End];
        Restore(snapshot);
        return null;
    }

    private FieldDeclaration ParseField(int start, IReadOnlyList<string> modifiers, TypeSyntax type, int nameStart, string firstName)
    {
        var variables = new List<VariableDeclarator>();
        string name = firstName;
        int variableStart = nameStart;
        while (true)
        {
            Expression? initializer = Accept("=") ? ParseVariableInitializer() : null;
            variables.Add(new VariableDeclarator(SpanFrom(variableStart), name, initializer));
            if (!Accept(",")) break;
            variableStart = _current.Start;
            name = ExpectIdentifier();
        }
        Expect(";");
        return new FieldDeclaration(SpanFrom(start), modifiers, type, variables);
    }

    private MethodDeclaration ParseMethod(int start, IReadOnlyList<string> modifiers, TypeSyntax returnType, string name)
    {
        IReadOnlyList<TypeParameter> typeParameters = ParseTypeParameters();
        IReadOnlyList<Parameter> parameters = ParseParameterList();
        IReadOnlyList<TypeConstraint> constraints = ParseConstraints();
        Block? body = null;
        if (Is("=>")) body = ParseExpressionBody(returnType is PredefinedType { Keyword: "void" });
        else if (Is("{")) body = ParseBlock();
        else Expect(";");
        return new MethodDeclaration(SpanFrom(start), modifiers, returnType, name, typeParameters, parameters, constraints, body);
    }

    private ConstructorDeclaration ParseConstructor(int start, IReadOnlyList<string> modifiers)
    {
        string name = Advance().Text;
        IReadOnlyList<Parameter> parameters = ParseParameterList();
        ConstructorInitializer? initializer = null;
        if (Accept(":"))
        {
            int initializerStart = _current.Start;
            bool isBase = Is("base");
            if (!Accept("base") && !Accept("this")) Error(DiagnosticCodes.ExpectedToken, "expected 'base' or 'this'", CurrentSpan());
            IReadOnlyList<Argument> arguments = Is("(") ? ParseArguments(")") : [];
            initializer = new ConstructorInitializer(SpanFrom(initializerStart), isBase, arguments);
        }
        Block? body = null;
        if (Is("{")) body = ParseBlock();
        else Expect(";");
        return new ConstructorDeclaration(SpanFrom(start), modifiers, name, parameters, initializer, body);
    }

    private PropertyDeclaration ParseProperty(int start, IReadOnlyList<string> modifiers, TypeSyntax type, string name)
    {
        Advance();
        var accessors = new List<Accessor>();
        while (!AtEnd && !Is("}"))
        {
            int before = _current.Start;
            accessors.Add(ParseAccessor());
            if (_current.Start == before) Advance();
        }
        Expect("}");
        if (Is("="))
        {
            NotSupported("property initializers");
            SkipMember();
        }
        return new PropertyDeclaration(SpanFrom(start), modifiers, type, name, accessors);
    }

    private Accessor ParseAccessor()
    {
        int start = _current.Start;
        List<string> attributes = ParseAttributeNames();
        return ParseAccessorBody(start) with { Attributes = attributes };
    }

    private Accessor ParseAccessorBody(int start)
    {
        List<string> modifiers = ParseModifiers();
        if (!IsContextual("get") && !IsContextual("set") && !IsContextual("init") && !IsContextual("add") && !IsContextual("remove"))
        {
            Error(DiagnosticCodes.ExpectedToken, "expected 'get' or 'set'", CurrentSpan());
            return new Accessor(SpanFrom(start), "", modifiers, null);
        }
        string kind = Advance().Text;
        Block? body = null;
        if (Is("=>")) body = ParseExpressionBody(false);
        else if (Is("{")) body = ParseBlock();
        else Expect(";");
        return new Accessor(SpanFrom(start), kind, modifiers, body);
    }

    private IReadOnlyList<Parameter> ParseParameterList()
    {
        var parameters = new List<Parameter>();
        if (!Expect("(")) return parameters;
        while (!AtEnd && !Is(")"))
        {
            parameters.Add(ParseParameter());
            if (!Accept(",")) break;
        }
        Expect(")");
        return parameters;
    }

    private Parameter ParseParameter()
    {
        int start = _current.Start;
        IReadOnlyList<string> attributes = ParseAttributeNames();
        bool isParams = Accept("params");
        RefKind kind = ParseRefKind();
        TypeSyntax type = ParseType();
        string name = ExpectIdentifier();
        Expression? defaultValue = Accept("=") ? ParseExpression() : null;
        return new Parameter(SpanFrom(start), kind, isParams, type, name, defaultValue) { Attributes = attributes };
    }

    private RefKind ParseRefKind()
    {
        if (Accept("ref")) return RefKind.Ref;
        if (Accept("out")) return RefKind.Out;
        if (Accept("in")) return RefKind.In;
        return RefKind.None;
    }

    private Block ParseExpressionBody(bool isVoid)
    {
        Advance();
        Expression expression = ParseExpression();
        Expect(";");
        Statement statement = isVoid
            ? new ExpressionStatement(expression.Span, expression)
            : new ReturnStatement(expression.Span, expression);
        return new Block(expression.Span, [statement]);
    }

    private List<string> ParseAttributeNames()
    {
        var names = new List<string>();
        while (Is("["))
        {
            Advance();
            while (!AtEnd && !Is("]"))
            {
                if ((IsIdentifier || _current.Kind == TokenKind.Keyword) && PeekIs(":"))
                {
                    Advance();
                    Advance();
                }
                names.Add(ParseQualifiedName());
                if (Is("(")) SkipBalanced("(", ")");
                if (!Accept(",")) break;
            }
            Expect("]");
        }
        return names;
    }

    private EventDeclaration ParseEvent(int start, IReadOnlyList<string> modifiers)
    {
        Advance();
        TypeSyntax type = ParseType();
        string name = ExpectIdentifier();
        if (Is("{"))
        {
            var accessors = new List<Accessor>();
            if (Expect("{"))
            {
                while (!AtEnd && !Is("}"))
                {
                    int before = _current.Start;
                    accessors.Add(ParseAccessor());
                    if (_current.Start == before) Advance();
                }
                Expect("}");
            }
            return new EventDeclaration(SpanFrom(start), modifiers, type, name) { Accessors = accessors };
        }
        Expect(";");
        return new EventDeclaration(SpanFrom(start), modifiers, type, name);
    }

    private IndexerDeclaration ParseIndexer(int start, IReadOnlyList<string> modifiers, TypeSyntax type)
    {
        Advance();
        var parameters = new List<Parameter>();
        if (Expect("["))
        {
            while (!AtEnd && !Is("]"))
            {
                parameters.Add(ParseParameter());
                if (!Accept(",")) break;
            }
            Expect("]");
        }
        var accessors = new List<Accessor>();
        if (Is("=>"))
        {
            Block body = ParseExpressionBody(false);
            accessors.Add(new Accessor(body.Span, "get", [], body));
        }
        else if (Expect("{"))
        {
            while (!AtEnd && !Is("}"))
            {
                int before = _current.Start;
                accessors.Add(ParseAccessor());
                if (_current.Start == before) Advance();
            }
            Expect("}");
        }
        return new IndexerDeclaration(SpanFrom(start), modifiers, type, parameters, accessors);
    }
}
