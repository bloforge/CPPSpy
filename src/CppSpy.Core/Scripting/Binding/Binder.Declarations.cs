using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private void DeclareClass(string ns, ClassDeclaration declaration)
    {
        string full = ScriptSymbols.Qualify(ns, declaration.Name);
        if (declaration.Kind != ClassKind.Class)
        {
            Unsupported(declaration.Span, "structs and interfaces are not supported in scripts yet");
            return;
        }
        if (declaration.TypeParameters.Count > 0)
        {
            Unsupported(declaration.Span, "generic classes are not supported in scripts yet");
            return;
        }
        var existing = _symbols.TopLevelTypes(full);
        if (existing.Count > 1)
        {
            Error("CS0101", declaration.Span, $"more than one type named {full} exists in the game");
            return;
        }
        var scope = existing.Count == 1 ? ExistingScope(ns, full, existing[0]) : NewScope(ns, full);
        if (scope is null)
        {
            Unsupported(declaration.Span, $"{full} could not be bound");
            return;
        }
        _classes.Add(scope);
        _class = scope;
        if (scope.IsNew && declaration.BaseTypes.Count > 0) DeclareBase(scope, declaration);
        foreach (var member in declaration.Members) DeclareMember(member);
        if (scope.IsNew)
        {
            LayoutFields(scope, declaration.Span);
            _boundClasses.Add(new BoundClass(ns, declaration.Name, scope.BaseType, scope.Fields));
        }
        _class = null;
    }

    private ClassScope? ExistingScope(string ns, string full, int definition)
    {
        if (_symbols.ByvalType(definition) is not { } reference) return null;
        var thisType = _symbols.Describe(reference);
        if (thisType is null) return null;
        return new ClassScope { Namespace = ns, FullName = full, ThisType = thisType, ThisRef = reference };
    }

    private static ClassScope NewScope(string ns, string full) =>
        new() { Namespace = ns, FullName = full, ThisType = new CsType(CsTypeKind.Class, full, -1, null, null) };

    private void DeclareBase(ClassScope scope, ClassDeclaration declaration)
    {
        var baseType = ResolveType(declaration.BaseTypes[0]);
        if (baseType is null) return;
        if (baseType.Kind != CsTypeKind.Class)
        {
            Unsupported(declaration.BaseTypes[0].Span, "only a class can be the base of a script class");
            return;
        }
        scope.BaseType = baseType;
    }

    private void DeclareMember(MemberDeclaration member)
    {
        switch (member)
        {
            case FieldDeclaration field:
                DeclareField(field);
                break;
            case MethodDeclaration method:
                DeclareMethod(method);
                break;
            case ConstructorDeclaration constructor:
                DeclareConstructor(constructor);
                break;
            case PropertyDeclaration property:
                DeclareProperty(property);
                break;
            default:
                Unsupported(member.Span, "this member is not supported in scripts yet");
                break;
        }
    }

    private void DeclareField(FieldDeclaration field)
    {
        if (ResolveType(field.Type) is not { } type) return;
        bool isStatic = field.Modifiers.Contains("static");
        foreach (var variable in field.Variables)
        {
            if (variable.Initializer is not null)
            {
                Unsupported(variable.Span, "field initializers are not supported in scripts yet");
                continue;
            }
            if (_class!.IsNew)
            {
                if (_class.Fields.Any(existing => existing.Name == variable.Name))
                    Error("CS0102", variable.Span, $"the type already contains a field named {variable.Name}");
                else _class.Fields.Add(new BoundField(variable.Name, type, isStatic));
            }
            else if (_symbols.FieldsNamed(_class.ThisRef!, variable.Name).Count == 0)
                Unsupported(variable.Span, $"adding field {variable.Name} to an existing class is not supported yet");
        }
    }

    private void DeclareMethod(MethodDeclaration method)
    {
        if (method.TypeParameters.Count > 0)
        {
            Unsupported(method.Span, "generic methods are not supported in scripts yet");
            return;
        }
        if (ResolveType(method.ReturnType) is not { } returnType) return;
        if (ResolveParameters(method.Parameters) is not { } parameters) return;
        var attributeMode = AttributeMode(method.Attributes, method.Span);
        DeclareCallable(method.Name, method.Span, method.Modifiers.Contains("static"), returnType, parameters, method.Body, false, attributeMode);
    }

    private HookMode? AttributeMode(IReadOnlyList<string> attributes, TextSpan span)
    {
        HookMode? found = null;
        foreach (var attribute in attributes)
        {
            if (HookModeOf(attribute) is not { } mode) continue;
            if (found is { } previous && previous != mode)
            {
                Error("SC0005", span, "a method can have only one of prefix, postfix and replace");
                return previous;
            }
            found = mode;
        }
        return found;
    }

    private static HookMode? HookModeOf(string attribute)
    {
        string name = attribute[(attribute.LastIndexOf('.') + 1)..];
        if (name.EndsWith("Attribute", StringComparison.Ordinal)) name = name[..^"Attribute".Length];
        return name switch
        {
            "Prefix" => HookMode.Prefix,
            "Postfix" => HookMode.Postfix,
            "Replace" => HookMode.Replace,
            _ => null,
        };
    }

    private void DeclareConstructor(ConstructorDeclaration constructor)
    {
        if (constructor.Modifiers.Contains("static"))
        {
            Unsupported(constructor.Span, "static constructors are not supported in scripts yet");
            return;
        }
        if (constructor.Initializer is not null)
        {
            Unsupported(constructor.Span, "constructor initializers are not supported in scripts yet");
            return;
        }
        if (ResolveParameters(constructor.Parameters) is not { } parameters) return;
        DeclareCallable(".ctor", constructor.Span, false, CsTypes.Void, parameters, constructor.Body, ctor: true);
    }

    private void DeclareProperty(PropertyDeclaration property)
    {
        if (_class!.IsNew)
        {
            DeclareNewProperty(property);
            return;
        }
        var existing = _symbols.PropertiesNamed(_class.ThisRef!, property.Name).Where(p => p.DeclaringType == _class.Definition).ToList();
        if (existing.Count == 0)
        {
            Unsupported(property.Span, $"adding property {property.Name} to an existing class is not supported yet");
            return;
        }
        foreach (var accessor in property.Accessors)
        {
            bool getter = accessor.Kind == "get";
            var symbol = getter ? existing[0].Getter : existing[0].Setter;
            if (symbol is null)
            {
                Error("CS0546", accessor.Span, $"{property.Name} has no {accessor.Kind} accessor in the game");
                continue;
            }
            var parameters = getter
                ? new List<DeclaredParameter>()
                : new List<DeclaredParameter> { new("value", existing[0].Type, false) };
            _declared.Add(new DeclaredMethod
            {
                Name = symbol.Name,
                Span = accessor.Span,
                Owner = _class,
                ReturnType = symbol.ReturnType,
                Parameters = parameters,
                Target = new ExistingMethodTarget(symbol.MethodIndex),
                Mode = AttributeMode(accessor.Attributes, accessor.Span) ?? HookMode.Replace,
                Symbol = symbol,
                Body = accessor.Body,
            });
        }
    }

    private void DeclareNewProperty(PropertyDeclaration property)
    {
        if (ResolveType(property.Type) is not { } type) return;
        if (property.Accessors.Any(accessor => accessor.Kind is not ("get" or "set")))
        {
            Unsupported(property.Span, "only get and set accessors are supported in scripts yet");
            return;
        }
        bool isStatic = property.Modifiers.Contains("static");
        string backing = "<" + property.Name + ">k__BackingField";
        if (property.Accessors.Any(accessor => accessor.Body is null))
            _class!.Fields.Add(new BoundField(backing, type, isStatic));
        foreach (var accessor in property.Accessors)
        {
            var body = accessor.Body ?? AutoAccessorBody(accessor.Kind, accessor.Span, backing);
            var attributeMode = AttributeMode(accessor.Attributes, accessor.Span);
            if (accessor.Kind == "get")
                DeclareCallable("get_" + property.Name, accessor.Span, isStatic, type, Array.Empty<DeclaredParameter>(), body, false, attributeMode);
            else
                DeclareCallable("set_" + property.Name, accessor.Span, isStatic, CsTypes.Void, new[] { new DeclaredParameter("value", type, false) }, body, false, attributeMode);
        }
    }

    private static Block AutoAccessorBody(string kind, TextSpan span, string backing) =>
        kind == "get"
            ? new Block(span, [new ReturnStatement(span, new NameExpression(span, backing, []))])
            : new Block(span, [new ExpressionStatement(span, new AssignmentExpression(span, "=", new NameExpression(span, backing, []), new NameExpression(span, "value", [])))]);

    private MethodSymbol? ScriptGetter(ClassScope owner, string name, bool isStatic) =>
        _declared.FirstOrDefault(method => method.Owner == owner && method.Name == "get_" + name && method.IsStatic == isStatic)?.Symbol;

    private IReadOnlyList<DeclaredParameter>? ResolveParameters(IReadOnlyList<Parameter> parameters)
    {
        var result = new List<DeclaredParameter>();
        foreach (var parameter in parameters)
        {
            if (parameter.RefKind is RefKind.In || parameter.IsParams)
            {
                Unsupported(parameter.Span, "in and params parameters are not supported in scripts yet");
                return null;
            }
            if (parameter.Type is null || ResolveType(parameter.Type) is not { } type) return null;
            var declared = new DeclaredParameter(parameter.Name, type, parameter.RefKind != RefKind.None);
            if (parameter.DefaultValue is { } value)
            {
                if (ParameterDefault(parameter, value, type) is not { } optional) return null;
                declared = declared with { Default = optional };
            }
            result.Add(declared);
        }
        return result;
    }

    private OptionalValue? ParameterDefault(Parameter parameter, Expression value, CsType type)
    {
        if (parameter.RefKind != RefKind.None)
        {
            Error("CS1741", parameter.Span, $"ref and out parameter {parameter.Name} cannot have a default value");
            return null;
        }
        if (BindValue(value, type) is not { } bound || ConvertTo(bound, type, value.Span) is not { } converted) return null;
        switch (converted)
        {
            case BoundLiteral literal:
                return new OptionalValue(literal.Value);
            case BoundDefault:
                return new OptionalValue(null);
            default:
                Error("CS1736", value.Span, $"the default value of {parameter.Name} must be a constant");
                return null;
        }
    }

    private void DeclareCallable(string name, TextSpan span, bool isStatic, CsType returnType, IReadOnlyList<DeclaredParameter> parameters, Block? body, bool ctor, HookMode? attributeMode = null)
    {
        var owner = _class!;
        var types = parameters.Select(p => p.Type).ToList();
        var byRef = parameters.Select(p => p.ByRef).ToList();
        if (!owner.IsNew && FindExisting(owner, name, types, ctor) is { } existing)
        {
            bool hooked = existing.MethodIndex == _options.HookMethod;
            if (hooked) _hookDeclared = true;
            if (attributeMode is { } attributed && attributed != HookMode.Replace && _options.HookMethod >= 0 && !hooked)
            {
                Error("SC0006", span, $"{name} has a hook attribute but is not the hooked method");
                return;
            }
            _declared.Add(new DeclaredMethod
            {
                Name = name,
                Span = span,
                Owner = owner,
                ReturnType = returnType,
                Parameters = parameters,
                Target = new ExistingMethodTarget(existing.MethodIndex),
                Mode = attributeMode ?? (hooked ? _options.HookMode : HookMode.Replace),
                Symbol = existing,
                Body = body,
            });
            return;
        }
        if (!owner.IsNew && !ctor && _symbols.MethodsNamed(owner.ThisRef!, name).Count > 0)
        {
            Unsupported(span, $"adding an overload of {name} to an existing class is not supported yet");
            return;
        }
        var symbol = new MethodSymbol(-1, owner.Definition, name, isStatic, false, false, returnType, types, byRef, null)
        {
            ScriptType = owner.FullName,
            ScriptMethod = _declared.Count,
            ParameterNames = parameters.Select(p => p.Name).ToList(),
            ParameterDefaults = parameters.Select(p => p.Default).ToList(),
        };
        _declared.Add(new DeclaredMethod
        {
            Name = name,
            Span = span,
            Owner = owner,
            ReturnType = returnType,
            Parameters = parameters,
            Target = new NewMethodTarget(owner.Definition, owner.FullName, name),
            Mode = attributeMode ?? HookMode.Replace,
            Symbol = symbol,
            Body = body,
        });
    }

    private MethodSymbol? FindExisting(ClassScope owner, string name, IReadOnlyList<CsType> types, bool ctor)
    {
        var candidates = ctor ? _symbols.ConstructorsOf(owner.ThisRef!) : _symbols.MethodsNamed(owner.ThisRef!, name);
        foreach (var candidate in candidates)
        {
            if (candidate.DeclaringType != owner.Definition) continue;
            if (candidate.ParameterTypes.Count != types.Count) continue;
            if (candidate.ParameterTypes.Select((p, i) => SameType(ByValue(p), types[i])).All(same => same)) return candidate;
        }
        return null;
    }

    private void BindDeclaredMethods()
    {
        bool wrapperSeen = false;
        foreach (var method in _declared)
        {
            if (IsAwayFromCursor(method.Span)) continue;
            if (method.Mode != HookMode.Replace && method.Target is NewMethodTarget)
            {
                Error("SC0004", method.Span, "prefix and postfix need a method of the game class");
                continue;
            }
            if (method.Mode != HookMode.Replace)
            {
                if (wrapperSeen)
                {
                    Error("SC0003", method.Span, "only one prefix or postfix method is allowed per script");
                    continue;
                }
                wrapperSeen = true;
            }
            _class = method.Owner;
            BindMethod(method);
        }
        _class = null;
    }

    private void BindMethod(DeclaredMethod method)
    {
        var body = new BodyScope
        {
            ReturnType = method.ReturnType,
            IsStatic = method.IsStatic,
            Original = method.Target is ExistingMethodTarget && method.Mode == HookMode.Replace ? method.Symbol : null,
        };
        _body = body;
        body.Scopes.Add(new Dictionary<string, BoundVariable>(StringComparer.Ordinal));
        var parameters = new List<BoundVariable>();
        for (int i = 0; i < method.Parameters.Count; i++)
        {
            var parameter = method.Parameters[i];
            var variable = new BoundVariable(NextId(), parameter.Name, parameter.Type, VariableKind.Parameter, i) { ByRef = parameter.ByRef };
            parameters.Add(variable);
            DeclareLocal(variable, method.Span);
        }
        BoundBlock block;
        if (method.Body is null)
        {
            Error("CS0501", method.Span, $"{method.Name} must declare a body");
            block = new BoundBlock(Array.Empty<BoundStatement>());
        }
        else block = BindBlock(method.Body);
        if (method.ReturnType.Kind != CsTypeKind.Void && !EndsAbruptly(block))
            Error("CS0161", method.Span, $"{method.Name} does not return a value on every path");
        _methods.Add(new BoundMethod(method.Name, method.Target, method.Mode, method.IsStatic, method.ReturnType, parameters, body.Locals, block) { Span = method.Span });
        _body = null;
    }
}
