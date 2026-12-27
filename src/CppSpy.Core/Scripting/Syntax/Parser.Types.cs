namespace CppSpy.Core.Scripting.Syntax;

internal sealed partial class Parser
{
    private static readonly HashSet<string> GenericFollowers = new(StringComparer.Ordinal)
    {
        "(", ".", ")", "]", ";", ",", "}", ":", "?", "==", "!=", "&&", "||", "&", "|", "^", "??", "::",
    };

    private TypeSyntax ParseType(bool allowNullable = true)
    {
        TypeSyntax type = ParseNonArrayType();
        while (true)
        {
            int start = type.Span.Start;
            if (Is("[") && (PeekIs("]") || PeekIs(",")))
            {
                int rank = ParseRankSpecifier();
                type = new ArrayType(SpanFrom(start), type, rank);
            }
            else if (allowNullable && Is("?"))
            {
                Advance();
                type = new NullableType(SpanFrom(start), type);
            }
            else if (Is("*"))
            {
                Advance();
                type = new PointerType(SpanFrom(start), type);
            }
            else
            {
                return type;
            }
        }
    }

    private TypeSyntax ParseNonArrayType()
    {
        SkipGlobalAlias();
        int start = _current.Start;
        if (TooDeep()) return new NamedType(new TextSpan(start, 0), null, "", []);
        if (IsPredefinedKeyword())
        {
            string keyword = Advance().Text;
            return new PredefinedType(SpanFrom(start), keyword);
        }
        if (!IsIdentifier)
        {
            Error(DiagnosticCodes.ExpectedType, "expected type", CurrentSpan());
            return new NamedType(new TextSpan(start, 0), null, "", []);
        }
        TypeSyntax? type = null;
        while (true)
        {
            string name = Advance().Text;
            IReadOnlyList<TypeSyntax> arguments = Is("<") ? ParseTypeArguments() : [];
            type = new NamedType(SpanFrom(start), type, name, arguments);
            if (!Is(".") || !PeekIsIdentifier()) return type;
            Advance();
        }
    }

    private void SkipGlobalAlias()
    {
        if (IsContextual("global") && PeekIs("::"))
        {
            Advance();
            Advance();
        }
    }

    private int ParseRankSpecifier()
    {
        Advance();
        int rank = 1;
        while (Accept(",")) rank++;
        Expect("]");
        return rank;
    }

    private IReadOnlyList<TypeSyntax> ParseTypeArguments()
    {
        Advance();
        var arguments = new List<TypeSyntax>();
        do
        {
            arguments.Add(ParseType());
        }
        while (Accept(","));
        ExpectCloseAngle();
        return arguments;
    }

    private IReadOnlyList<TypeSyntax>? TryParseTypeArguments()
    {
        Snapshot snapshot = Save();
        IReadOnlyList<TypeSyntax> arguments = ParseTypeArguments();
        if (_diagnostics.Count == snapshot.Diagnostics && _current.Kind == TokenKind.Punctuator && GenericFollowers.Contains(_current.Text))
        {
            return arguments;
        }
        Restore(snapshot);
        return null;
    }

    private bool TryParseTypeQuietly(out TypeSyntax? type)
    {
        Snapshot snapshot = Save();
        type = ParseType();
        if (_diagnostics.Count == snapshot.Diagnostics) return true;
        Restore(snapshot);
        type = null;
        return false;
    }

    private static bool IsVarType(TypeSyntax type) => type is NamedType { Qualifier: null, Name: "var", TypeArguments: { Count: 0 } };
}
