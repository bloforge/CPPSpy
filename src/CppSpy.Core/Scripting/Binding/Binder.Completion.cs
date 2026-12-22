using CppSpy.Core.Scripting.Completion;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private static readonly string[] StatementKeywords =
    {
        "as", "base", "break", "case", "const", "continue", "default", "do", "else", "false", "for", "foreach", "if", "in", "is", "lock",
        "new", "null", "out", "ref", "return", "switch", "this", "throw", "true", "typeof", "var", "while",
    };

    private CursorQuery? _cursor;
    private IReadOnlyList<CompletionItem>? _found;

    internal static IReadOnlyList<CompletionItem>? Complete(SyntaxTree tree, ScriptSymbols symbols, CursorQuery cursor)
    {
        var binder = new Binder(symbols, new BindOptions()) { _cursor = cursor };
        binder.Run(tree);
        return binder._found;
    }

    private bool AtCursor(string name) => _cursor is { } cursor && _found is null && name == cursor.Marker;

    private bool IsAwayFromCursor(TextSpan span) => _cursor is { } cursor && (cursor.Offset < span.Start || cursor.Offset > span.End);

    private void Found(IEnumerable<CompletionItem> items) =>
        _found = _cursor!.SignaturesOf is { } name
            ? items.Where(item => item.Kind == CompletionKind.Method && item.Text == name).ToList()
            : items.ToList();

    private void FoundName() => Found(_cursor!.Created ? CreatedItems(null) : _body is null ? TypeItems() : NameItems());

    private void FoundType(NamedType named)
    {
        if (named.Qualifier is null) FoundName();
        else if (QualifierText(named.Qualifier) is { } qualifier) Found(_cursor!.Created ? CreatedItems(qualifier) : QualifiedItems(qualifier));
    }

    private void FoundMember(NameResult target)
    {
        if (target.Namespace is { } ns) Found(QualifiedItems(ns));
        else if (target.Type is { } type) Found(MemberItems(type, true));
        else if (target.Value is { } value) Found(MemberItems(value.Type, false));
    }

    private void FoundBaseMember()
    {
        if (_class?.ThisRef is { } owner && _symbols.BaseOf(owner) is { } parent) Found(_symbols.MembersOf(parent, false));
        else if (_class?.BaseType is { } baseType) Found(MemberItems(baseType, false));
    }

    private IEnumerable<CompletionItem> NameItems()
    {
        var locals = _body!.Scopes.SelectMany(scope => scope.Values).Select(local => new CompletionItem(local.Name, CompletionKind.Local, $"{local.Type.Name} {local.Name}"));
        bool? isStatic = _body.IsStatic ? true : null;
        var members = _class is null ? Enumerable.Empty<CompletionItem>() : MemberItems(_class.ThisType, isStatic);
        var original = _body.Original is { } hook ? new[] { new CompletionItem("Original", CompletionKind.Method, $"{hook.ReturnType.Name} Original({string.Join(", ", hook.ParameterTypes.Select(type => type.Name))})") } : [];
        var keywords = StatementKeywords.Select(keyword => new CompletionItem(keyword, CompletionKind.Keyword, "keyword"));
        return locals.Concat(original).Concat(members).Concat(TypeItems()).Concat(keywords);
    }

    private IEnumerable<CompletionItem> TypeItems()
    {
        var namespaces = new HashSet<string>(_usings, StringComparer.Ordinal) { "" };
        for (string ns = _class?.Namespace ?? ""; ns.Length > 0; ns = ParentNamespace(ns)) namespaces.Add(ns);
        var nested = _class is { Definition: >= 0 } owner ? _symbols.NestedTypeItems(owner.Definition) : Enumerable.Empty<CompletionItem>();
        var declared = _scriptTypeNames.Select(name => new CompletionItem(name[(name.LastIndexOf('.') + 1)..], CompletionKind.Type, "class " + name));
        var predefined = SyntaxKeywords.Predefined.Select(keyword => new CompletionItem(keyword, CompletionKind.Keyword, "keyword"));
        return nested.Concat(declared).Concat(_symbols.TypeItemsIn(namespaces)).Concat(_symbols.NamespaceItems("")).Concat(predefined);
    }

    private IEnumerable<CompletionItem> QualifiedItems(string qualifier)
    {
        if (FindType(qualifier, 0) is { } owner) return _symbols.NestedTypeItems(owner);
        if (_symbols.TypeDefinition(qualifier) is { } type) return _symbols.NestedTypeItems(type);
        return _symbols.TypeItemsIn(new HashSet<string>(StringComparer.Ordinal) { qualifier }).Concat(_symbols.NamespaceItems(qualifier));
    }

    private IEnumerable<CompletionItem> CreatedItems(string? qualifier)
    {
        if (_cursor!.SignaturesOf is not { } name) return qualifier is null ? TypeItems() : QualifiedItems(qualifier);
        int? definition = qualifier is null ? FindType(name, 0) : _symbols.TypeDefinition(ScriptSymbols.Qualify(qualifier, name));
        if (definition is { } found) return _symbols.ConstructorItems(found, name);
        string? script = ScriptTypeName(name);
        return _declared.Where(method => method.Owner.FullName == script && method.Name == ".ctor").Select(method => DeclaredItem(method, name));
    }

    private IEnumerable<CompletionItem> MemberItems(CsType type, bool? isStatic)
    {
        if (_class is { IsNew: true } current && current.ThisType == type || ScriptClassOf(type) is not null) return ScriptItems(type, isStatic);
        if (type.Kind == CsTypeKind.Array)
            return new[] { new CompletionItem("Length", CompletionKind.Property, "int Length { get; }") }
                .Concat(_symbols.TypeDefinition("System.Array") is { } array && _symbols.ByvalType(array) is { } reference ? _symbols.MembersOf(reference, isStatic) : []);
        if (_symbols.ReceiverOf(type) is not { } receiver) return Enumerable.Empty<CompletionItem>();
        var members = _symbols.MembersOf(receiver, isStatic);
        return isStatic == true && type.TypeDef >= 0 ? members.Concat(_symbols.NestedTypeItems(type.TypeDef)) : members;
    }

    private IEnumerable<CompletionItem> ScriptItems(CsType type, bool? isStatic)
    {
        if (ScriptClassOf(type) is not { } script) return Enumerable.Empty<CompletionItem>();
        var fields = script.Fields.Where(field => isStatic is null || field.IsStatic == isStatic).Select(field => new CompletionItem(field.Name, CompletionKind.Field, $"{field.Type.Name} {field.Name}"));
        var methods = _declared.Where(method => method.Owner == script && method.Name[0] != '.' && (isStatic is null || method.IsStatic == isStatic)).Select(method => DeclaredItem(method, method.Name));
        var inherited = script.BaseType is { } parent ? MemberItems(parent, isStatic) : Enumerable.Empty<CompletionItem>();
        return fields.Concat(methods).Concat(inherited);
    }

    private static CompletionItem DeclaredItem(DeclaredMethod method, string name)
    {
        string parameters = string.Join(", ", method.Parameters.Select(parameter => $"{parameter.Type.Name} {parameter.Name}"));
        string result = method.Name == ".ctor" ? "" : method.ReturnType.Name + " ";
        return new CompletionItem(name, CompletionKind.Method, $"{result}{name}({parameters})");
    }
}
