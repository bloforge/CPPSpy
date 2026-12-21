using CppSpy.Core.Scripting.Syntax;
using TypeRef = CppSpy.Core.Il2Cpp.TypeRef;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundExpression? BindTypeOverloadCall(TypeRef? owner, string name, IReadOnlyList<TypeSyntax> typeArguments, IReadOnlyList<BoundExpression> args, BoundExpression? value, bool typed, TextSpan span, out bool handled)
    {
        handled = false;
        if (owner is null || typeArguments.Count != 1 || !_symbols.HasTypeOverload(name)) return null;
        if (ResolveType(typeArguments[0]) is not { } argument || SystemType() is not { } systemType) return null;
        var methods = _symbols.MethodsNamed(owner, name).Where(method => _symbols.IsUnityMethod(method) && method.ReturnType.IsReference).ToList();
        for (int position = 0; position <= args.Count; position++)
        {
            int at = position;
            var fit = methods.Where(method => method.ParameterTypes.Count == args.Count + 1 && !method.ParameterByRef[at] && SameType(method.ParameterTypes[at], systemType)).ToList();
            if (fit.Count == 0) continue;
            handled = true;
            var inserted = args.Take(at).Append(new BoundTypeOf(argument, systemType)).Concat(args.Skip(at)).ToList();
            if (Resolve(fit, inserted, span, name, out var converted) is not { } method) return null;
            BoundExpression? receiver = value;
            if (method.IsStatic)
            {
                if (value is not null)
                {
                    Error("CS0176", span, $"{name} is a static member and cannot be called through an instance");
                    return null;
                }
                receiver = null;
            }
            else if (value is null)
            {
                if (typed)
                {
                    Error("CS0120", span, $"an object reference is required to call {name}");
                    return null;
                }
                if (ThisReceiver(span) is not { } implicitThis) return null;
                receiver = implicitThis;
            }
            return new BoundConversion(new BoundCall(receiver, method, converted, CallKindFor(method, false)), ConversionKind.Cast, argument);
        }
        return null;
    }
}
