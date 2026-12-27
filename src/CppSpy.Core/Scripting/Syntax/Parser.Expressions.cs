namespace CppSpy.Core.Scripting.Syntax;

internal sealed partial class Parser
{
    private static readonly HashSet<string> AssignmentOperators = new(StringComparer.Ordinal)
    {
        "=", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "<<=", ">>=", "??=",
    };

    private Expression ParseExpression() => ParseAssignment();

    private Expression ParseAssignment()
    {
        int start = _current.Start;
        if (TooDeep()) return new NameExpression(new TextSpan(start, 0), "", []);
        if (IsLambdaStart()) return ParseLambda();
        Expression target = ParseBinary(1);
        if (_current.Kind == TokenKind.Punctuator && AssignmentOperators.Contains(_current.Text))
        {
            string op = Advance().Text;
            Expression value = Is("{") ? ParseInitializer() : ParseAssignment();
            return new AssignmentExpression(SpanFrom(start), op, target, value);
        }
        if (Is("?"))
        {
            return ParseConditional(start, target);
        }
        return target;
    }

    private Expression ParseConditional(int start, Expression condition)
    {
        Advance();
        Expression whenTrue = ParseExpression();
        Expect(":");
        Expression whenFalse = ParseExpression();
        return new ConditionalExpression(SpanFrom(start), condition, whenTrue, whenFalse);
    }

    private static int BinaryPrecedence(string op) => op switch
    {
        "??" => 1,
        "||" => 2,
        "&&" => 3,
        "|" => 4,
        "^" => 5,
        "&" => 6,
        "==" or "!=" => 7,
        "<" or ">" or "<=" or ">=" or "is" or "as" => 8,
        "<<" or ">>" => 9,
        "+" or "-" => 10,
        "*" or "/" or "%" => 11,
        _ => 0,
    };

    private Expression ParseBinary(int minPrecedence)
    {
        int start = _current.Start;
        Expression left = ParseUnary();
        while (true)
        {
            string op = _current.Text;
            if (_current.Kind is not (TokenKind.Punctuator or TokenKind.Keyword)) return left;
            int precedence = BinaryPrecedence(op);
            if (precedence == 0 || precedence < minPrecedence) return left;
            if (op is "is" or "as")
            {
                left = ParseTypeTest(start, left);
                continue;
            }
            Advance();
            Expression right = ParseBinary(op == "??" ? precedence : precedence + 1);
            left = new BinaryExpression(SpanFrom(start), op, left, right);
        }
    }

    private Expression ParseTypeTest(int start, Expression operand)
    {
        bool isAs = Advance().Text == "as";
        if (isAs) return new AsExpression(SpanFrom(start), operand, ParseType(allowNullable: false));
        bool negated = IsContextual("not");
        if (negated) Advance();
        if (Is("null"))
        {
            int nullStart = _current.Start;
            Advance();
            var nullLiteral = new LiteralExpression(SpanFrom(nullStart), LiteralKind.Null, null, "");
            return new BinaryExpression(SpanFrom(start), negated ? "!=" : "==", operand, nullLiteral);
        }
        TypeSyntax type = ParseType(allowNullable: false);
        string? designation = IsIdentifier ? Advance().Text : null;
        Expression test = new IsExpression(SpanFrom(start), operand, type, designation);
        return negated ? new PrefixExpression(SpanFrom(start), "!", test) : test;
    }

    private Expression ParseUnary()
    {
        int start = _current.Start;
        if (TooDeep()) return new NameExpression(new TextSpan(start, 0), "", []);
        if (_current.Kind == TokenKind.Punctuator && _current.Text is "+" or "-" or "!" or "~" or "++" or "--")
        {
            string op = Advance().Text;
            return new PrefixExpression(SpanFrom(start), op, ParseUnary());
        }
        if (Is("(") && TryParseCast(start) is { } cast) return cast;
        return ParsePostfix(ParsePrimary());
    }

    private Expression? TryParseCast(int start)
    {
        Snapshot snapshot = Save();
        Advance();
        if (!IsIdentifier && !IsPredefinedKeyword())
        {
            Restore(snapshot);
            return null;
        }
        if (!TryParseTypeQuietly(out TypeSyntax? type) || type is null || !Is(")"))
        {
            Restore(snapshot);
            return null;
        }
        bool predefined = type is PredefinedType;
        Advance();
        if (!StartsCastOperand(predefined))
        {
            Restore(snapshot);
            return null;
        }
        Expression operand = ParseUnary();
        return new CastExpression(SpanFrom(start), type, operand);
    }

    private bool StartsCastOperand(bool predefined)
    {
        switch (_current.Kind)
        {
            case TokenKind.Identifier:
            case TokenKind.Integer:
            case TokenKind.Real:
            case TokenKind.Character:
            case TokenKind.String:
            case TokenKind.InterpolatedString:
                return true;
            case TokenKind.Keyword:
                return _current.Text is "this" or "base" or "new" or "typeof" or "default" or "true" or "false" or "null" or "checked" or "unchecked" or "sizeof" || predefined;
            case TokenKind.Punctuator:
                return _current.Text is "(" or "!" or "~" || predefined && _current.Text is "+" or "-" or "++" or "--";
            default:
                return false;
        }
    }

    private Expression ParsePostfix(Expression expression)
    {
        while (true)
        {
            int start = expression.Span.Start;
            if (Is("."))
            {
                Advance();
                string name = ExpectIdentifier();
                IReadOnlyList<TypeSyntax> typeArguments = (Is("<") ? TryParseTypeArguments() : null) ?? Array.Empty<TypeSyntax>();
                expression = new MemberAccessExpression(SpanFrom(start), expression, name, typeArguments);
            }
            else if (Is("("))
            {
                expression = new InvocationExpression(SpanFrom(start), expression, ParseArguments(")"));
            }
            else if (Is("["))
            {
                expression = new ElementAccessExpression(SpanFrom(start), expression, ParseArguments("]"));
            }
            else if (Is("++") || Is("--"))
            {
                string op = Advance().Text;
                expression = new PostfixExpression(SpanFrom(start), op, expression);
            }
            else if (Is("!") && IsForgivenessEnd())
            {
                Advance();
            }
            else
            {
                return expression;
            }
        }
    }

    private bool IsForgivenessEnd()
    {
        Token next = Peek();
        return next.Kind == TokenKind.EndOfFile || next.Kind == TokenKind.Punctuator && next.Text is "." or "(" or ")" or ";" or "," or "]" or "[" or "}";
    }

    private IReadOnlyList<Argument> ParseArguments(string close)
    {
        Advance();
        var arguments = new List<Argument>();
        while (!AtEnd && !Is(close))
        {
            arguments.Add(ParseArgument());
            if (!Accept(",")) break;
        }
        Expect(close);
        return arguments;
    }

    private Argument ParseArgument()
    {
        int start = _current.Start;
        string? name = null;
        if (IsIdentifier && PeekIs(":"))
        {
            name = Advance().Text;
            Advance();
        }
        RefKind kind = ParseRefKind();
        Expression value = kind == RefKind.Out && TryParseOutDeclaration(start) is { } declaration ? declaration : ParseExpression();
        return new Argument(SpanFrom(start), kind, name, value);
    }

    private Expression? TryParseOutDeclaration(int start)
    {
        Snapshot snapshot = Save();
        TypeSyntax? type = null;
        if (IsContextual("var")) Advance();
        else if (!TryParseTypeQuietly(out type))
        {
            Restore(snapshot);
            return null;
        }
        if (IsIdentifier && (PeekIs(",") || PeekIs(")")))
        {
            string name = Advance().Text;
            return new DeclarationExpression(SpanFrom(start), type, name);
        }
        Restore(snapshot);
        return null;
    }

    private Expression ParsePrimary()
    {
        int start = _current.Start;
        Token token = _current;
        switch (token.Kind)
        {
            case TokenKind.Integer:
                Advance();
                return new LiteralExpression(SpanFrom(start), LiteralKind.Integer, token.Value, token.Suffix);
            case TokenKind.Real:
                Advance();
                return new LiteralExpression(SpanFrom(start), LiteralKind.Real, token.Value, token.Suffix);
            case TokenKind.Character:
                Advance();
                return new LiteralExpression(SpanFrom(start), LiteralKind.Character, token.Value, "");
            case TokenKind.String:
                Advance();
                return new LiteralExpression(SpanFrom(start), LiteralKind.String, token.Value, "");
            case TokenKind.InterpolatedString:
                return ParseInterpolatedString();
            case TokenKind.Identifier:
                return ParseName();
            case TokenKind.Keyword:
                return ParseKeywordPrimary(start);
            case TokenKind.Punctuator when token.Text == "(":
                Advance();
                Expression inner = ParseExpression();
                Expect(")");
                return new ParenthesizedExpression(SpanFrom(start), inner);
            default:
                Error(DiagnosticCodes.ExpectedExpression, "expected expression", CurrentSpan());
                return new NameExpression(new TextSpan(start, 0), "", []);
        }
    }

    private Expression ParseName()
    {
        SkipGlobalAlias();
        int start = _current.Start;
        string name = Advance().Text;
        IReadOnlyList<TypeSyntax>? typeArguments = Is("<") ? TryParseTypeArguments() : null;
        return new NameExpression(SpanFrom(start), name, typeArguments ?? Array.Empty<TypeSyntax>());
    }

    private Expression ParseKeywordPrimary(int start)
    {
        switch (_current.Text)
        {
            case "true":
            case "false":
                bool value = Advance().Text == "true";
                return new LiteralExpression(SpanFrom(start), LiteralKind.Boolean, value, "");
            case "null":
                Advance();
                return new LiteralExpression(SpanFrom(start), LiteralKind.Null, null, "");
            case "this":
                Advance();
                return new ThisExpression(SpanFrom(start));
            case "base":
                Advance();
                return new BaseExpression(SpanFrom(start));
            case "new":
                return ParseNew(start);
            case "throw":
                Advance();
                Expression thrown = ParseExpression();
                return new ThrowExpression(SpanFrom(start), thrown);
            case "typeof":
                Advance();
                Expect("(");
                TypeSyntax typeOf = ParseType();
                Expect(")");
                return new TypeOfExpression(SpanFrom(start), typeOf);
            case "default":
                return ParseDefault(start);
            case "checked" or "unchecked" or "sizeof" or "stackalloc":
                NotSupported($"{_current.Text} expressions");
                Advance();
                return new NameExpression(SpanFrom(start), "", []);
        }
        if (IsPredefinedKeyword() && PeekIs("."))
        {
            string keyword = Advance().Text;
            return new NameExpression(SpanFrom(start), keyword, []);
        }
        Error(DiagnosticCodes.ExpectedExpression, "expected expression", CurrentSpan());
        return new NameExpression(new TextSpan(start, 0), "", []);
    }

    private Expression ParseDefault(int start)
    {
        Advance();
        if (!Accept("(")) return new DefaultExpression(SpanFrom(start), null);
        TypeSyntax type = ParseType();
        Expect(")");
        return new DefaultExpression(SpanFrom(start), type);
    }

    private Expression ParseNew(int start)
    {
        Advance();
        if (Is("["))
        {
            return ParseArrayCreation(start, null);
        }
        if (Is("("))
        {
            IReadOnlyList<Argument> arguments = ParseArguments(")");
            InitializerExpression? initializer = Is("{") ? ParseInitializer() : null;
            return new ObjectCreationExpression(SpanFrom(start), null, arguments, initializer);
        }
        TypeSyntax type = ParseNonArrayType();
        if (Is("?") && (PeekIs("(") || PeekIs("[")))
        {
            Advance();
            type = new NullableType(SpanFrom(start), type);
        }
        if (Is("[")) return ParseArrayCreation(start, type);
        IReadOnlyList<Argument> constructorArguments = Is("(") ? ParseArguments(")") : [];
        InitializerExpression? objectInitializer = Is("{") ? ParseInitializer() : null;
        return new ObjectCreationExpression(SpanFrom(start), type, constructorArguments, objectInitializer);
    }

    private Expression ParseArrayCreation(int start, TypeSyntax? baseType)
    {
        var lengths = new List<Expression>();
        int rank = ParseArrayDimensions(lengths);
        TypeSyntax? elementType = baseType;
        while (Is("["))
        {
            int extra = ParseRankSpecifier();
            if (elementType is null)
            {
                NotSupported("implicitly typed jagged arrays");
                break;
            }
            elementType = new ArrayType(SpanFrom(start), elementType, extra);
        }
        InitializerExpression? initializer = Is("{") ? ParseInitializer() : null;
        return new ArrayCreationExpression(SpanFrom(start), elementType, lengths, rank, initializer);
    }

    private int ParseArrayDimensions(List<Expression> lengths)
    {
        Advance();
        int rank = 1;
        if (Is(","))
        {
            while (Accept(",")) rank++;
        }
        else if (!Is("]"))
        {
            lengths.Add(ParseExpression());
            while (Accept(","))
            {
                lengths.Add(ParseExpression());
                rank++;
            }
        }
        Expect("]");
        return rank;
    }

    private InitializerExpression ParseInitializer()
    {
        int start = _current.Start;
        if (TooDeep()) return new InitializerExpression(new TextSpan(start, 0), []);
        Advance();
        var items = new List<Expression>();
        while (!AtEnd && !Is("}"))
        {
            items.Add(Is("{") ? ParseInitializer() : ParseExpression());
            if (!Accept(",")) break;
        }
        Expect("}");
        return new InitializerExpression(SpanFrom(start), items);
    }

    private bool IsLambdaStart()
    {
        if (IsIdentifier) return PeekIs("=>");
        if (!Is("(")) return false;
        Snapshot snapshot = Save();
        int depth = 0;
        bool isLambda = false;
        while (!AtEnd)
        {
            if (Is("(")) depth++;
            else if (Is(")") && --depth == 0)
            {
                Advance();
                isLambda = Is("=>");
                break;
            }
            Advance();
        }
        Restore(snapshot);
        return isLambda;
    }

    private LambdaExpression ParseLambda()
    {
        int start = _current.Start;
        var parameters = new List<Parameter>();
        if (IsIdentifier)
        {
            int nameStart = _current.Start;
            string name = Advance().Text;
            parameters.Add(new Parameter(SpanFrom(nameStart), RefKind.None, false, null, name, null));
        }
        else
        {
            Advance();
            while (!AtEnd && !Is(")"))
            {
                parameters.Add(ParseLambdaParameter());
                if (!Accept(",")) break;
            }
            Expect(")");
        }
        Expect("=>");
        SyntaxNode body = Is("{") ? ParseBlock() : ParseExpression();
        return new LambdaExpression(SpanFrom(start), parameters, body);
    }

    private Parameter ParseLambdaParameter()
    {
        int start = _current.Start;
        RefKind kind = ParseRefKind();
        if (IsIdentifier && (PeekIs(",") || PeekIs(")")))
        {
            string implicitName = Advance().Text;
            return new Parameter(SpanFrom(start), kind, false, null, implicitName, null);
        }
        TypeSyntax type = ParseType();
        string name = ExpectIdentifier();
        return new Parameter(SpanFrom(start), kind, false, type, name, null);
    }
}
