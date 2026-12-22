using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private CsType? ResolveType(TypeSyntax syntax)
    {
        switch (syntax)
        {
            case PredefinedType predefined:
                return PredefinedType(predefined.Keyword, predefined.Span, report: true);
            case ArrayType array:
                if (array.Rank != 1)
                {
                    Unsupported(array.Span, "only single dimension arrays are supported in scripts yet");
                    return null;
                }
                return ResolveType(array.ElementType) is { } element ? ArrayOf(element, array.Span) : null;
            case NamedType named:
                return ResolveNamed(named);
            default:
                Unsupported(syntax.Span, "this type is not supported in scripts yet");
                return null;
        }
    }

    private CsType? PredefinedType(string keyword, TextSpan span, bool report)
    {
        CsType? type = keyword switch
        {
            "void" => CsTypes.Void,
            "bool" => CsTypes.Bool,
            "char" => CsTypes.Char,
            "sbyte" => CsTypes.SByte,
            "byte" => CsTypes.Byte,
            "short" => CsTypes.Short,
            "ushort" => CsTypes.UShort,
            "int" => CsTypes.Int,
            "uint" => CsTypes.UInt,
            "long" => CsTypes.Long,
            "ulong" => CsTypes.ULong,
            "float" => CsTypes.Float,
            "double" => CsTypes.Double,
            "string" => _symbols.StringType,
            "object" => _symbols.ObjectType,
            _ => null,
        };
        if (type is null && report && keyword is "decimal")
            Unsupported(span, "decimal is not supported in scripts yet");
        else if (type is null && report && keyword is "string" or "object")
            Error("CS0246", span, $"the type {keyword} is not in the game");
        return type;
    }

    private CsType? ResolveNamed(NamedType named)
    {
        if (AtCursor(named.Name))
        {
            FoundType(named);
            return null;
        }
        int arity = named.TypeArguments.Count;
        if (named.Qualifier is NamedType { TypeArguments.Count: > 0 } generic) return ResolveNestedOfInstance(generic, named);
        string? qualifier = QualifierText(named.Qualifier);
        int? definition = qualifier is null ? FindType(named.Name, arity) : QualifiedDefinition(named.Qualifier, qualifier, named.Name, arity);
        if (definition is null && qualifier is null && arity == 0 && ScriptTypeName(named.Name) is { } scriptName)
            return new CsType(CsTypeKind.Class, scriptName, -1, null, null);
        if (definition is null)
        {
            Error("CS0246", named.Span, $"the type or namespace name {QualifiedKey(qualifier, named.Name, arity)} could not be found");
            return null;
        }
        if (arity == 0) return TypeResult(definition.Value, named.Span)?.Type;
        var args = new List<TypeRef>();
        foreach (var argument in named.TypeArguments)
        {
            if (ResolveType(argument) is not { } argType) return null;
            args.Add(_symbols.RefOf(argType));
        }
        if (_symbols.GenericInstance(definition.Value, args) is not { } instance)
        {
            Error("CS0246", named.Span, $"{named.Name} with these type arguments is not in the game");
            return null;
        }
        return _symbols.Describe(instance);
    }

    private CsType? ResolveNestedOfInstance(NamedType outerSyntax, NamedType named)
    {
        if (ResolveNamed(outerSyntax) is not { Ref: { } outer }) return null;
        if (_symbols.NestedType(outer.TypeDef, named.Name) is not { } nested)
        {
            Error("CS0246", named.Span, $"the type or namespace name {named.Name} could not be found");
            return null;
        }
        if (!_symbols.IsGenericDefinition(nested)) return TypeResult(nested, named.Span)?.Type;
        var args = new List<TypeRef>(outer.Args);
        foreach (var argument in named.TypeArguments)
        {
            if (ResolveType(argument) is not { } argType) return null;
            args.Add(_symbols.RefOf(argType));
        }
        if (_symbols.GenericInstance(nested, args) is not { } instance)
        {
            Error("CS0246", named.Span, $"{outerSyntax.Name}.{named.Name} with these type arguments is not in the game");
            return null;
        }
        return _symbols.Describe(instance);
    }

    private int? QualifiedDefinition(TypeSyntax? qualifier, string text, string name, int arity)
    {
        if (qualifier is NamedType { Qualifier: null, TypeArguments.Count: 0 } owner && FindType(owner.Name, 0) is { } outer && _symbols.NestedType(outer, QualifiedKey(null, name, arity)) is { } nested)
            return nested;
        return _symbols.TypeDefinition(QualifiedKey(text, name, arity));
    }

    private static string? QualifierText(TypeSyntax? qualifier) => qualifier switch
    {
        null => null,
        NamedType named => (QualifierText(named.Qualifier) is { } outer ? outer + "." : "") + named.Name,
        _ => null,
    };

    private static string QualifiedKey(string? qualifier, string name, int arity)
    {
        string text = qualifier is null ? name : qualifier + "." + name;
        return arity == 0 ? text : text + "`" + arity;
    }

    private int? FindType(string name, int arity)
    {
        string key = arity == 0 ? name : name + "`" + arity;
        if (arity == 0 && _aliases.TryGetValue(name, out var alias)) return _symbols.TypeDefinition(alias);
        if (arity == 0 && _class?.ThisRef is { } owner && _symbols.NestedType(owner.TypeDef, name) is { } nested) return nested;
        for (string ns = _class?.Namespace ?? ""; ; ns = ParentNamespace(ns))
        {
            if (_symbols.TopLevelTypes(ScriptSymbols.Qualify(ns, key)) is { Count: > 0 } found) return found[0];
            if (ns.Length == 0) break;
        }
        foreach (var directive in _usings)
            if (_symbols.TopLevelTypes(ScriptSymbols.Qualify(directive, key)) is { Count: > 0 } found) return found[0];
        return null;
    }

    private string? ScriptTypeName(string name)
    {
        for (string ns = _class?.Namespace ?? ""; ; ns = ParentNamespace(ns))
        {
            string full = ScriptSymbols.Qualify(ns, name);
            if (_scriptTypeNames.Contains(full)) return full;
            if (ns.Length == 0) return null;
        }
    }

    private static string ParentNamespace(string ns)
    {
        int dot = ns.LastIndexOf('.');
        return dot < 0 ? "" : ns[..dot];
    }
}
