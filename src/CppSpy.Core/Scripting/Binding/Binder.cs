using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private readonly ScriptSymbols _symbols;
    private readonly BindOptions _options;
    private readonly List<Diagnostic> _diagnostics = new();
    private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);
    private readonly List<string> _usings = new();
    private readonly List<ClassScope> _classes = new();
    private readonly List<DeclaredMethod> _declared = new();
    private readonly List<BoundClass> _boundClasses = new();
    private readonly List<BoundMethod> _methods = new();
    private readonly HashSet<string> _scriptTypeNames = new(StringComparer.Ordinal);
    private ClassScope? _class;
    private BodyScope? _body;
    private int _nextId;
    private bool _hookDeclared;

    private Binder(ScriptSymbols symbols, BindOptions options)
    {
        _symbols = symbols;
        _options = options;
    }

    public static BoundScript Bind(SyntaxTree tree, ScriptSymbols symbols, BindOptions options) =>
        new Binder(symbols, options).Run(tree);

    private BoundScript Run(SyntaxTree tree)
    {
        _diagnostics.AddRange(tree.Diagnostics);
        foreach (var ns in tree.Root.Namespaces) CollectTypeNames(ns, "");
        foreach (var type in tree.Root.Types) CollectTypeName("", type);
        foreach (var directive in tree.Root.Usings) AddUsing(directive);
        foreach (var ns in tree.Root.Namespaces) CollectNamespace(ns, "");
        foreach (var declaration in tree.Root.Types) DeclareType("", declaration);
        foreach (var ns in tree.Root.Namespaces) DeclareNamespace(ns, "");
        BindDeclaredMethods();
        if (_options.HookMethod >= 0 && !_hookDeclared)
            Error("CS0103", new TextSpan(0, 0), "the script has no method for the hooked method");
        return new BoundScript(_methods, _boundClasses, _diagnostics);
    }

    private void CollectTypeNames(NamespaceDeclaration declaration, string parent)
    {
        string name = ScriptSymbols.Qualify(parent, declaration.Name);
        foreach (var type in declaration.Types) CollectTypeName(name, type);
        foreach (var child in declaration.Namespaces) CollectTypeNames(child, name);
    }

    private void CollectTypeName(string ns, TypeDeclaration declaration)
    {
        if (declaration is ClassDeclaration) _scriptTypeNames.Add(ScriptSymbols.Qualify(ns, declaration.Name));
    }

    private void CollectNamespace(NamespaceDeclaration declaration, string parent)
    {
        foreach (var directive in declaration.Usings) AddUsing(directive);
        foreach (var child in declaration.Namespaces) CollectNamespace(child, ScriptSymbols.Qualify(parent, declaration.Name));
    }

    private void AddUsing(UsingDirective directive)
    {
        if (directive.IsStatic)
        {
            Unsupported(directive.Span, "using static is not supported in scripts yet");
            return;
        }
        if (directive.Alias is { } alias) _aliases[alias] = directive.Name;
        else _usings.Add(directive.Name);
    }

    private void DeclareNamespace(NamespaceDeclaration declaration, string parent)
    {
        string name = ScriptSymbols.Qualify(parent, declaration.Name);
        foreach (var type in declaration.Types) DeclareType(name, type);
        foreach (var child in declaration.Namespaces) DeclareNamespace(child, name);
    }

    private void DeclareType(string ns, TypeDeclaration declaration)
    {
        if (declaration is ClassDeclaration classDeclaration) DeclareClass(ns, classDeclaration);
        else Unsupported(declaration.Span, "only classes are supported in scripts yet");
    }

    private void Error(string code, TextSpan span, string message) =>
        _diagnostics.Add(new Diagnostic(DiagnosticSeverity.Error, code, message, span));

    private void Warning(string code, TextSpan span, string message) =>
        _diagnostics.Add(new Diagnostic(DiagnosticSeverity.Warning, code, message, span));

    private void Unsupported(TextSpan span, string message) => Error("SC0001", span, message);

    private int NextId() => _nextId++;
}
