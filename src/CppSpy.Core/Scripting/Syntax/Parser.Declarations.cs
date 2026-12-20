namespace CppSpy.Core.Scripting.Syntax;

internal sealed partial class Parser
{
    private CompilationUnit ParseCompilationUnit()
    {
        var usings = new List<UsingDirective>();
        var namespaces = new List<NamespaceDeclaration>();
        var types = new List<TypeDeclaration>();
        ParseNamespaceBody(usings, namespaces, types, inBlock: false);
        return new CompilationUnit(new TextSpan(0, _text.Length), usings, namespaces, types);
    }

    private void ParseNamespaceBody(List<UsingDirective> usings, List<NamespaceDeclaration> namespaces, List<TypeDeclaration> types, bool inBlock)
    {
        while (!AtEnd && !(inBlock && Is("}")))
        {
            int before = _current.Start;
            if (Is("using")) usings.Add(ParseUsing());
            else if (Is("namespace")) namespaces.Add(ParseNamespace());
            else if (!Accept(";")) ParseTopLevelType(types);
            if (_current.Start == before) Advance();
        }
    }

    private void ParseTopLevelType(List<TypeDeclaration> types)
    {
        int start = _current.Start;
        List<string> attributes = ParseAttributeNames();
        List<string> modifiers = ParseModifiers();
        if (!IsTypeKeyword())
        {
            Error(DiagnosticCodes.ExpectedMember, "expected type declaration", CurrentSpan());
            SkipMember();
            return;
        }
        types.Add(ParseTypeDeclaration(start, modifiers) with { Attributes = attributes });
    }

    private UsingDirective ParseUsing()
    {
        int start = Advance().Start;
        bool isStatic = Accept("static");
        string? alias = null;
        if (IsIdentifier && PeekIs("="))
        {
            alias = Advance().Text;
            Advance();
        }
        string name = ParseQualifiedName();
        Expect(";");
        return new UsingDirective(SpanFrom(start), name, alias, isStatic);
    }

    private NamespaceDeclaration ParseNamespace()
    {
        int start = Advance().Start;
        string name = ParseQualifiedName();
        var usings = new List<UsingDirective>();
        var namespaces = new List<NamespaceDeclaration>();
        var types = new List<TypeDeclaration>();
        if (Accept(";"))
        {
            ParseNamespaceBody(usings, namespaces, types, inBlock: false);
        }
        else if (Expect("{"))
        {
            ParseNamespaceBody(usings, namespaces, types, inBlock: true);
            Expect("}");
        }
        return new NamespaceDeclaration(SpanFrom(start), name, usings, namespaces, types);
    }

    private string ParseQualifiedName()
    {
        string name = ExpectIdentifier();
        while (Is(".") && PeekIsIdentifier())
        {
            Advance();
            name = $"{name}.{Advance().Text}";
        }
        return name;
    }

    private List<string> ParseModifiers()
    {
        var modifiers = new List<string>();
        while (true)
        {
            if (_current.Kind == TokenKind.Keyword && SyntaxKeywords.Modifiers.Contains(_current.Text))
            {
                modifiers.Add(Advance().Text);
            }
            else if (IsContextual("partial") && Peek() is { Kind: TokenKind.Keyword } next && next.Text is "class" or "struct" or "interface")
            {
                modifiers.Add(Advance().Text);
            }
            else
            {
                return modifiers;
            }
        }
    }

    private TypeDeclaration ParseTypeDeclaration(int start, IReadOnlyList<string> modifiers) => Is("enum")
        ? ParseEnum(start, modifiers)
        : Is("delegate") ? ParseDelegate(start, modifiers) : ParseClass(start, modifiers);

    private ClassDeclaration ParseClass(int start, IReadOnlyList<string> modifiers)
    {
        ClassKind kind = Advance().Text switch
        {
            "struct" => ClassKind.Struct,
            "interface" => ClassKind.Interface,
            _ => ClassKind.Class,
        };
        string name = ExpectIdentifier();
        IReadOnlyList<TypeParameter> typeParameters = ParseTypeParameters();
        var baseTypes = new List<TypeSyntax>();
        if (Accept(":")) baseTypes = ParseTypeList();
        IReadOnlyList<TypeConstraint> constraints = ParseConstraints();
        var members = new List<MemberDeclaration>();
        if (Expect("{"))
        {
            ParseMembers(name, members);
            Expect("}");
        }
        return new ClassDeclaration(SpanFrom(start), modifiers, name, kind, typeParameters, baseTypes, constraints, members);
    }

    private void ParseMembers(string className, List<MemberDeclaration> members)
    {
        while (!AtEnd && !Is("}"))
        {
            int before = _current.Start;
            ParseMember(className, members);
            if (_current.Start == before) Advance();
        }
    }

    private List<TypeSyntax> ParseTypeList()
    {
        var types = new List<TypeSyntax>();
        do
        {
            types.Add(ParseType());
        }
        while (Accept(","));
        return types;
    }

    private EnumDeclaration ParseEnum(int start, IReadOnlyList<string> modifiers)
    {
        Advance();
        string name = ExpectIdentifier();
        TypeSyntax? underlying = Accept(":") ? ParseType() : null;
        var members = new List<EnumMember>();
        if (Expect("{"))
        {
            while (!AtEnd && !Is("}"))
            {
                int memberStart = _current.Start;
                string memberName = ExpectIdentifier();
                Expression? value = Accept("=") ? ParseExpression() : null;
                members.Add(new EnumMember(SpanFrom(memberStart), memberName, value));
                if (!Accept(",")) break;
            }
            Expect("}");
        }
        return new EnumDeclaration(SpanFrom(start), modifiers, name, underlying, members);
    }

    private DelegateDeclaration ParseDelegate(int start, IReadOnlyList<string> modifiers)
    {
        Advance();
        TypeSyntax returnType = ParseType();
        string name = ExpectIdentifier();
        ParseTypeParameters();
        IReadOnlyList<Parameter> parameters = ParseParameterList();
        ParseConstraints();
        Expect(";");
        return new DelegateDeclaration(SpanFrom(start), modifiers, name, returnType, parameters);
    }

    private IReadOnlyList<TypeParameter> ParseTypeParameters()
    {
        var parameters = new List<TypeParameter>();
        if (!Is("<")) return parameters;
        Advance();
        while (!AtEnd && !Is(">"))
        {
            int start = _current.Start;
            if (!Accept("in")) Accept("out");
            string name = ExpectIdentifier();
            parameters.Add(new TypeParameter(SpanFrom(start), name));
            if (!Accept(",")) break;
        }
        ExpectCloseAngle();
        return parameters;
    }

    private IReadOnlyList<TypeConstraint> ParseConstraints()
    {
        var constraints = new List<TypeConstraint>();
        while (IsContextual("where"))
        {
            Advance();
            string typeParameter = ExpectIdentifier();
            Expect(":");
            do
            {
                constraints.Add(ParseConstraint(typeParameter));
            }
            while (Accept(","));
        }
        return constraints;
    }

    private TypeConstraint ParseConstraint(string typeParameter)
    {
        int start = _current.Start;
        if (Accept("class")) return new TypeConstraint(SpanFrom(start), typeParameter, ConstraintKind.Class, null);
        if (Accept("struct")) return new TypeConstraint(SpanFrom(start), typeParameter, ConstraintKind.Struct, null);
        if (Is("new") && PeekIs("("))
        {
            Advance();
            Advance();
            Expect(")");
            return new TypeConstraint(SpanFrom(start), typeParameter, ConstraintKind.New, null);
        }
        if (IsContextual("unmanaged"))
        {
            Advance();
            return new TypeConstraint(SpanFrom(start), typeParameter, ConstraintKind.Unmanaged, null);
        }
        if (IsContextual("notnull"))
        {
            Advance();
            return new TypeConstraint(SpanFrom(start), typeParameter, ConstraintKind.NotNull, null);
        }
        TypeSyntax type = ParseType();
        return new TypeConstraint(SpanFrom(start), typeParameter, ConstraintKind.Type, type);
    }
}
