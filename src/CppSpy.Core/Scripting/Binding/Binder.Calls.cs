using CppSpy.Core.Scripting.Syntax;
using TypeRef = CppSpy.Core.Il2Cpp.TypeRef;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundExpression? BindInvocation(InvocationExpression invocation)
    {
        switch (invocation.Callee)
        {
            case NameExpression { Name: "Original" } when FindLocal("Original") is null && _body?.Original is { } hook:
                return BindOriginal(hook, invocation);
            case NameExpression { Name: "Original" } when FindLocal("Original") is null:
                Error("SC0002", invocation.Span, "Original can only be called from a replace hook");
                return null;
            case NameExpression name:
                return BindNamedCall(name, invocation);
            case MemberAccessExpression { Target: NameExpression { Name: "CppSpy" }, Name: "Unsupported" } when invocation.Arguments is [{ Value: LiteralExpression { Value: string message } }]:
                Error("SC0007", invocation.Span, message);
                return null;
            case MemberAccessExpression member:
                var math = BindMath(member, invocation, out bool handled);
                return handled ? math : BindMemberCall(member, invocation);
            default:
                Unsupported(invocation.Span, "this kind of call is not supported in scripts yet");
                return null;
        }
    }

    private BoundExpression? BindOriginal(MethodSymbol hook, InvocationExpression invocation)
    {
        if (BindArguments(invocation.Arguments) is not { } args) return null;
        var method = Resolve(new[] { hook }, args, invocation.Span, "Original", out var converted);
        return method is null ? null : new BoundOriginalCall(hook, converted);
    }

    private BoundExpression? BindNamedCall(NameExpression name, InvocationExpression invocation)
    {
        if (BindArguments(invocation.Arguments) is not { } args) return null;
        var candidates = ImplicitCandidates(name, args);
        if (candidates.Count == 0 && name.TypeArguments.Count > 0)
        {
            var overloaded = BindTypeOverloadCall(OwnRef, name.Name, name.TypeArguments, args, null, false, name.Span, out bool handled);
            if (handled) return overloaded;
        }
        if (candidates.Count == 0)
        {
            Error("CS0103", name.Span, $"the name {name.Name} does not exist in the current context");
            return null;
        }
        var method = Resolve(candidates, args, name.Span, name.Name, out var converted);
        if (method is null) return null;
        BoundExpression? receiver = null;
        if (!method.IsStatic && ThisReceiver(name.Span) is { } implicitThis) receiver = implicitThis;
        else if (!method.IsStatic) return null;
        return new BoundCall(receiver, method, converted, CallKindFor(method, false));
    }

    private BoundExpression? BindMemberCall(MemberAccessExpression member, InvocationExpression invocation)
    {
        if (BindArguments(invocation.Arguments) is not { } args) return null;
        bool viaBase = member.Target is BaseExpression;
        IReadOnlyList<MethodSymbol> candidates;
        BoundExpression? receiver = null;
        bool typed = false;
        if (viaBase)
        {
            if ((_class?.ThisRef is { } owner ? _symbols.BaseOf(owner) : OwnRef) is not { } baseRef)
            {
                Error("CS1511", member.Span, "base is not available here");
                return null;
            }
            candidates = _symbols.MethodsNamed(baseRef, member.Name);
            if (ThisReceiver(member.Span) is not { } implicitThis) return null;
            receiver = implicitThis;
        }
        else
        {
            var target = BindTarget(member.Target);
            if (target is null) return null;
            if (target.Namespace is not null)
            {
                Error("CS0103", member.Span, $"the name {target.Namespace} does not exist in the current context");
                return null;
            }
            if (target.Type is { } type)
            {
                candidates = CallCandidates(type, member.Name, member.TypeArguments, args);
                typed = true;
                if (candidates.Count == 0 && member.TypeArguments.Count > 0)
                {
                    var overloaded = BindTypeOverloadCall(GameRefOf(type), member.Name, member.TypeArguments, args, null, true, member.Span, out bool handled);
                    if (handled) return overloaded;
                }
            }
            else
            {
                var value = target.Value!;
                var receiverType = value.Type.Kind == CsTypeKind.Array && _symbols.ObjectType is { } objectType ? objectType : value.Type;
                candidates = CallCandidates(receiverType, member.Name, member.TypeArguments, args);
                receiver = value;
                if (candidates.Count == 0 && member.TypeArguments.Count > 0)
                {
                    var overloaded = BindTypeOverloadCall(GameRefOf(receiverType), member.Name, member.TypeArguments, args, value, false, member.Span, out bool handled);
                    if (handled) return overloaded;
                }
            }
        }
        if (candidates.Count == 0)
        {
            Error("CS1061", member.Span, $"the type does not contain a definition for {member.Name}");
            return null;
        }
        var method = Resolve(candidates, args, member.Span, member.Name, out var converted);
        if (method is null) return null;
        if (method.IsStatic)
        {
            if (!typed && receiver is not null)
            {
                Error("CS0176", member.Span, $"{member.Name} is a static member and cannot be called through an instance");
                return null;
            }
            receiver = null;
        }
        else if (receiver?.Type.Kind is >= CsTypeKind.Bool and <= CsTypeKind.Double)
        {
            Unsupported(member.Span, "instance methods on numbers and bool are not supported in scripts yet");
            return null;
        }
        else if (typed)
        {
            Error("CS0120", member.Span, $"an object reference is required to call {member.Name}");
            return null;
        }
        if (receiver is { Type.Kind: CsTypeKind.Struct or CsTypeKind.Enum } unboxed && !viaBase)
        {
            if (method.DeclaringType == unboxed.Type.TypeDef) return new BoundCall(unboxed, method, converted, CallKind.Instance);
            if (_symbols.ObjectType is { } boxed) receiver = new BoundConversion(unboxed, ConversionKind.Box, boxed);
        }
        return new BoundCall(receiver, method, converted, CallKindFor(method, viaBase));
    }

    private IReadOnlyList<MethodSymbol> ImplicitMethods(string name)
    {
        if (_class is null) return Array.Empty<MethodSymbol>();
        var result = new List<MethodSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var symbol in DeclaredMethods(_class, name))
            if (seen.Add(_symbols.SignatureKey(symbol))) result.Add(symbol);
        if (OwnRef is { } owner)
            foreach (var symbol in _symbols.MethodsNamed(owner, name))
                if (seen.Add(_symbols.SignatureKey(symbol))) result.Add(symbol);
        return result;
    }

    private TypeRef? OwnRef => _class is null ? null : _class.ThisRef ?? GameRefOf(_class.ThisType);

    private TypeRef? GameRefOf(CsType type) =>
        ScriptClassOf(type) is not { } script ? _symbols.ClassRefOf(type)
        : (script.BaseType ?? _symbols.ObjectType) is { } parent ? _symbols.ClassRefOf(parent) : null;

    private IReadOnlyList<MethodSymbol> MethodCandidates(CsType type, string name)
    {
        if (ScriptClassOf(type) is { } script)
        {
            var declared = DeclaredMethods(script, name);
            if (GameRefOf(type) is not { } parent) return declared;
            var known = declared.Select(_symbols.SignatureKey).ToHashSet(StringComparer.Ordinal);
            return declared.Concat(_symbols.MethodsNamed(parent, name).Where(method => !known.Contains(_symbols.SignatureKey(method)))).ToList();
        }
        if (_symbols.ReceiverOf(type) is { } reference) return _symbols.MethodsNamed(reference, name);
        return Array.Empty<MethodSymbol>();
    }

    private IReadOnlyList<MethodSymbol> ImplicitCandidates(NameExpression name, IReadOnlyList<BoundExpression> args)
    {
        if (name.TypeArguments.Count > 0) return ImplicitGenericMethods(name.Name, name.TypeArguments);
        return ImplicitMethods(name.Name).Concat(InferredCandidates(OwnRef, name.Name, args)).ToList();
    }

    private IReadOnlyList<MethodSymbol> CallCandidates(CsType type, string name, IReadOnlyList<TypeSyntax> typeArguments, IReadOnlyList<BoundExpression> args)
    {
        if (typeArguments.Count > 0) return GenericMethodCandidates(type, name, typeArguments);
        return MethodCandidates(type, name).Concat(InferredCandidates(GameRefOf(type), name, args)).ToList();
    }

    private IReadOnlyList<MethodSymbol> InferredCandidates(TypeRef? receiver, string name, IReadOnlyList<BoundExpression> args) =>
        receiver is null ? Array.Empty<MethodSymbol>() : _symbols.GenericMethodsInferred(receiver, name, args.Select(arg => arg.Type).ToList());

    private IReadOnlyList<MethodSymbol> ImplicitGenericMethods(string name, IReadOnlyList<TypeSyntax> typeArguments) =>
        OwnRef is { } owner ? GenericCandidates(owner, name, typeArguments) : Array.Empty<MethodSymbol>();

    private IReadOnlyList<MethodSymbol> GenericMethodCandidates(CsType type, string name, IReadOnlyList<TypeSyntax> typeArguments) =>
        GameRefOf(type) is { } reference ? GenericCandidates(reference, name, typeArguments) : Array.Empty<MethodSymbol>();

    private IReadOnlyList<MethodSymbol> GenericCandidates(TypeRef receiver, string name, IReadOnlyList<TypeSyntax> typeArguments)
    {
        var arguments = new List<TypeRef>();
        foreach (var argument in typeArguments)
        {
            if (ResolveType(argument) is not { } type) return Array.Empty<MethodSymbol>();
            if (_symbols.ClassRefOf(type) is not { } reference)
            {
                Unsupported(argument.Span, "this type argument is not supported in scripts yet");
                return Array.Empty<MethodSymbol>();
            }
            arguments.Add(reference);
        }
        return _symbols.MethodsNamed(receiver, name, arguments);
    }

    private List<MethodSymbol> DeclaredMethods(ClassScope owner, string name) =>
        _declared.Where(method => method.Owner == owner && method.Name == name).Select(method => method.Symbol).ToList();

    private ClassScope? ScriptClassOf(CsType type)
    {
        if (type.TypeDef >= 0 || type.Kind is not (CsTypeKind.Class or CsTypeKind.Struct)) return null;
        return _classes.FirstOrDefault(scope => scope.IsNew && scope.FullName == type.Name);
    }

    private CallKind CallKindFor(MethodSymbol method, bool viaBase)
    {
        if (method.IsStatic) return CallKind.Static;
        if (viaBase) return CallKind.Instance;
        if (method.DeclaringType >= 0 && _symbols.IsInterface(method.DeclaringType)) return CallKind.Interface;
        return method.IsVirtual || method.IsAbstract ? CallKind.Virtual : CallKind.Instance;
    }

    private List<BoundExpression>? BindArguments(IReadOnlyList<Argument> arguments)
    {
        var result = new List<BoundExpression>();
        foreach (var argument in arguments)
        {
            if (BindArgument(argument) is not { } bound) return null;
            result.Add(argument.Name is null ? bound : new NamedArgument(argument.Name, bound));
        }
        return result;
    }

    private BoundExpression? BindArgument(Argument argument)
    {
        if (argument.RefKind == RefKind.Out && argument.Value is DeclarationExpression or NameExpression { Name: "_" }) return PendingOut(argument.Value);
        if (argument.RefKind is RefKind.Ref or RefKind.Out)
        {
            if (BindValue(argument.Value) is not { } read) return null;
            if (ToLValue(read, argument.Span) is not { Storage: { } place })
            {
                Unsupported(argument.Span, "ref and out need a variable or a field in scripts yet");
                return null;
            }
            return new RefArgument(place);
        }
        if (argument.RefKind != RefKind.None)
        {
            Unsupported(argument.Span, "in arguments are not supported in scripts yet");
            return null;
        }
        return BindValue(argument.Value);
    }

    private MethodSymbol? Resolve(IReadOnlyList<MethodSymbol> candidates, IReadOnlyList<BoundExpression> args, TextSpan span, string name, out BoundExpression[] converted)
    {
        converted = Array.Empty<BoundExpression>();
        var viable = new List<Applicable>();
        foreach (var candidate in candidates)
        {
            if (Arrange(candidate, args) is not { } arranged) continue;
            var ranks = new int[args.Count];
            bool applicable = true;
            for (int i = 0; i < args.Count && applicable; i++)
            {
                int at = arranged.Positions[i];
                var parameter = candidate.ParameterTypes[at];
                var arg = arranged.Values[at];
                if (arg is RefArgument reference)
                {
                    applicable = candidate.ParameterByRef[at] && SameType(reference.Type, ByValue(parameter));
                }
                else if (arg is OutDeclaration pending)
                {
                    applicable = candidate.ParameterByRef[at] && (pending.Declared is null || SameType(pending.Declared, ByValue(parameter)));
                }
                else if (candidate.ParameterByRef[at]) applicable = false;
                else if (ImplicitRank(arg, parameter) is { } rank) ranks[i] = rank;
                else applicable = false;
            }
            if (applicable) viable.Add(new Applicable(candidate, ranks, arranged));
        }
        if (viable.Count == 0)
        {
            ReportNoOverload(candidates, args, span, name);
            return null;
        }
        var best = viable.Where(v => !viable.Any(other => !ReferenceEquals(other.Method, v.Method) && Better(other, v))).ToList();
        if (best.Count > 1 && !best.All(b => _symbols.SignatureKey(b.Method) == _symbols.SignatureKey(best[0].Method)))
        {
            Error("CS0121", span, $"the call to {name} is ambiguous");
            return null;
        }
        var chosen = best[0].Method;
        var arguments = best[0].Arguments.Values;
        var values = new BoundExpression[arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            if (arguments[i] is RefArgument reference)
            {
                values[i] = reference.Place;
                continue;
            }
            if (arguments[i] is OutDeclaration pending)
            {
                values[i] = DeclareOutVariable(pending, chosen.ParameterTypes[i]);
                continue;
            }
            if (ConvertTo(arguments[i], chosen.ParameterTypes[i], span) is not { } value) return null;
            values[i] = value;
        }
        converted = values;
        return chosen;
    }

    private sealed record Arranged(BoundExpression[] Values, int[] Positions, int Filled);

    private sealed record Applicable(MethodSymbol Method, int[] Ranks, Arranged Arguments);

    private static Arranged? Arrange(MethodSymbol candidate, IReadOnlyList<BoundExpression> args)
    {
        int count = candidate.ParameterTypes.Count;
        if (args.Count > count) return null;
        var values = new BoundExpression?[count];
        var positions = new int[args.Count];
        bool named = false;
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is NamedArgument argument)
            {
                named = true;
                int at = IndexOfParameter(candidate, argument.Name);
                if (at < 0 || values[at] is not null) return null;
                values[at] = argument.Value;
                positions[i] = at;
                continue;
            }
            if (named) return null;
            values[i] = args[i];
            positions[i] = i;
        }
        int filled = 0;
        for (int i = 0; i < count; i++)
        {
            if (values[i] is not null) continue;
            if (i >= candidate.ParameterDefaults.Count || candidate.ParameterDefaults[i] is not { } optional) return null;
            var type = candidate.ParameterTypes[i];
            values[i] = optional.Value is null ? new BoundDefault(type) : new BoundLiteral(type, optional.Value);
            filled++;
        }
        return new Arranged(values!, positions, filled);
    }

    private static int IndexOfParameter(MethodSymbol candidate, string name)
    {
        for (int i = 0; i < candidate.ParameterNames.Count; i++)
            if (candidate.ParameterNames[i] == name) return i;
        return -1;
    }

    private bool Better(Applicable a, Applicable b)
    {
        bool strictly = false;
        for (int i = 0; i < a.Ranks.Length; i++)
        {
            if (a.Ranks[i] > b.Ranks[i]) return false;
            if (a.Ranks[i] < b.Ranks[i])
            {
                strictly = true;
                continue;
            }
            var pa = a.Method.ParameterTypes[a.Arguments.Positions[i]];
            var pb = b.Method.ParameterTypes[b.Arguments.Positions[i]];
            if (SameType(pa, pb)) continue;
            bool aToB = ImplicitRank(pa, pb) is not null, bToA = ImplicitRank(pb, pa) is not null;
            if (aToB && !bToA) strictly = true;
            else if (bToA && !aToB) return false;
        }
        return strictly || (a.Arguments.Filled == 0 && b.Arguments.Filled > 0);
    }

    private static CsType ByValue(CsType type)
    {
        if (type.Ref is not { ByRef: true } known) return type;
        var value = new TypeRef
        {
            Code = known.Code,
            Pinned = known.Pinned,
            TypeDef = known.TypeDef,
            Element = known.Element,
            Args = known.Args,
            GenericParam = known.GenericParam,
            Rank = known.Rank,
        };
        value.GenericDefIsValueType = known.GenericDefIsValueType;
        return type with { Ref = value };
    }

    private sealed record NamedArgument(string Name, BoundExpression Value) : BoundExpression(Value.Type);

    private sealed record RefArgument(BoundExpression Place) : BoundExpression(Place.Type);

    private sealed record OutDeclaration(CsType? Declared, string Name, TextSpan Span) : BoundExpression(CsTypes.Null);

    private OutDeclaration? PendingOut(Expression value)
    {
        if (value is NameExpression discard) return new OutDeclaration(null, "_", discard.Span);
        var declaration = (DeclarationExpression)value;
        CsType? declared = null;
        if (declaration.Type is not null && (declared = ResolveType(declaration.Type)) is null) return null;
        return new OutDeclaration(declared, declaration.Name, declaration.Span);
    }

    private BoundExpression DeclareOutVariable(OutDeclaration pending, CsType parameterType)
    {
        var variable = new BoundVariable(NextId(), pending.Name, pending.Declared ?? parameterType, VariableKind.Local, -1);
        if (pending.Name != "_") DeclareLocal(variable, pending.Span);
        _body!.Locals.Add(variable);
        return new BoundVariableAccess(variable);
    }

    private void ReportNoOverload(IReadOnlyList<MethodSymbol> candidates, IReadOnlyList<BoundExpression> args, TextSpan span, string name)
    {
        if (args.OfType<NamedArgument>().FirstOrDefault(argument => candidates.All(candidate => IndexOfParameter(candidate, argument.Name) < 0)) is { } unknown)
        {
            Error("CS1739", span, $"{name} has no parameter named {unknown.Name}");
            return;
        }
        if (args.Any(argument => argument is NamedArgument))
        {
            Error("CS1503", span, $"no overload of {name} matches these arguments");
            return;
        }
        var sameArity = candidates.Where(c => c.ParameterTypes.Count == args.Count).ToList();
        if (sameArity.Count == 0)
        {
            Error("CS1501", span, $"no overload of {name} takes {args.Count} arguments");
            return;
        }
        var method = sameArity[0];
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] is RefArgument && !method.ParameterByRef[i])
            {
                Error("CS1615", span, $"argument {i + 1} may not be passed with the ref keyword");
                return;
            }
            if (args[i] is not RefArgument && method.ParameterByRef[i])
            {
                Error("CS1620", span, $"argument {i + 1} must be passed with the ref or out keyword");
                return;
            }
            if (args[i] is RefArgument ? SameType(args[i].Type, ByValue(method.ParameterTypes[i])) : ImplicitRank(args[i], method.ParameterTypes[i]) is not null) continue;
            Error("CS1503", span, $"argument {i + 1}: cannot convert from {args[i].Type.Name} to {method.ParameterTypes[i].Name}");
            return;
        }
        Error("CS1503", span, $"no overload of {name} matches these arguments");
    }
}
