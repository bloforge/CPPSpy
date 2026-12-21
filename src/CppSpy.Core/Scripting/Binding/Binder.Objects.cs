using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private BoundExpression? BindObjectCreation(ObjectCreationExpression creation, CsType? expected)
    {
        var type = creation.Type is null ? expected : ResolveType(creation.Type);
        if (type is null)
        {
            if (creation.Type is null) Error("CS8716", creation.Span, "target-typed new needs a type here");
            return null;
        }
        if (type.Kind is CsTypeKind.Interface || IsAbstract(type))
        {
            Error("CS0144", creation.Span, $"cannot create an instance of {type.Name}");
            return null;
        }
        if (BindArguments(creation.Arguments) is not { } args) return null;
        BoundObjectCreation bound;
        if (args.Count == 0 && type.Kind is CsTypeKind.Struct or CsTypeKind.Enum)
            bound = new BoundObjectCreation(type, null, Array.Empty<BoundExpression>());
        else
        {
            var constructors = ConstructorCandidates(type);
            if (constructors.Count == 0 && args.Count == 0 && ScriptClassOf(type) is not null)
                return BindObjectInitializerOrCreation(new BoundObjectCreation(type, null, Array.Empty<BoundExpression>()), creation.Initializer);
            if (constructors.Count == 0)
            {
                Error("CS1729", creation.Span, $"{type.Name} has no constructor");
                return null;
            }
            var constructor = Resolve(constructors, args, creation.Span, type.Name, out var converted);
            if (constructor is null) return null;
            bound = new BoundObjectCreation(type, constructor, converted);
        }
        return BindObjectInitializerOrCreation(bound, creation.Initializer);
    }

    private BoundExpression? BindObjectInitializerOrCreation(BoundObjectCreation creation, InitializerExpression? initializer) =>
        initializer is null ? creation : BindObjectInitializer(creation, initializer);

    private IReadOnlyList<MethodSymbol> ConstructorCandidates(CsType type)
    {
        if (ScriptClassOf(type) is { } script) return DeclaredMethods(script, ".ctor");
        if (_symbols.ClassRefOf(type) is { } reference) return _symbols.ConstructorsOf(reference);
        return Array.Empty<MethodSymbol>();
    }

    private bool IsAbstract(CsType type) =>
        type.TypeDef >= 0 && type.TypeDef < _symbols.Program.Types.Length && (_symbols.Program.Types[type.TypeDef].IsAbstract) && type.Kind == CsTypeKind.Class;

    private BoundExpression? BindObjectInitializer(BoundObjectCreation creation, InitializerExpression initializer)
    {
        var type = creation.Type;
        var temp = new BoundVariable(NextId(), "$new", type, VariableKind.Local, -1);
        _body!.Locals.Add(temp);
        var receiver = new BoundVariableAccess(temp);
        var reference = _symbols.ClassRefOf(type);
        var assignments = new List<BoundExpression>();
        foreach (var item in initializer.Items)
        {
            if (item is not AssignmentExpression { Operator: "=", Target: NameExpression target } assignment)
            {
                Unsupported(item.Span, "only member assignments are supported in object initializers yet");
                return null;
            }
            if (BindMemberTarget(type, reference, receiver, target.Name, target.Span) is not { } member) return null;
            if (BindValue(assignment.Value, member.Type) is not { } value) return null;
            if (ConvertTo(value, member.Type, assignment.Value.Span) is not { } converted) return null;
            assignments.Add(Store(member, converted)!);
        }
        return new BoundObjectInitializer(creation, temp, assignments);
    }

    private LValue? BindMemberTarget(CsType type, TypeRef? reference, BoundExpression receiver, string name, TextSpan span)
    {
        if (ScriptClassOf(type) is { } script)
        {
            var scriptField = script.Fields.FirstOrDefault(f => f.Name == name && !f.IsStatic);
            if (scriptField is null) return NotAMember(type, name, span);
            var symbol = new FieldSymbol(-1, -1, name, scriptField.Type, false, scriptField.Offset) { ScriptType = script.FullName };
            return new LValue(scriptField.Type, new BoundFieldAccess(receiver, symbol), null, null, null, Array.Empty<BoundExpression>());
        }
        if (reference is null) return NotAMember(type, name, span);
        if (_symbols.FieldsNamed(reference, name).FirstOrDefault(f => !f.IsStatic) is { } field)
            return new LValue(field.Type, new BoundFieldAccess(receiver, field), null, null, null, Array.Empty<BoundExpression>());
        if (_symbols.PropertiesNamed(reference, name).FirstOrDefault(p => p.Setter is { IsStatic: false }) is { } property)
            return new LValue(property.Type, null, property.Setter, null, receiver, Array.Empty<BoundExpression>());
        return NotAMember(type, name, span);
    }

    private LValue? NotAMember(CsType type, string name, TextSpan span)
    {
        Error("CS0117", span, $"{type.Name} does not contain a definition for {name}");
        return null;
    }

    private BoundExpression? BindArrayCreation(ArrayCreationExpression array)
    {
        if (array.Rank > 1)
        {
            Unsupported(array.Span, "multi-dimensional arrays are not supported in scripts yet");
            return null;
        }
        CsType? element = array.ElementType is null ? null : ResolveType(array.ElementType);
        if (array.Initializer is { } initializer)
        {
            if (element is null)
            {
                if (initializer.Items.Count == 0 || BindValue(initializer.Items[0]) is not { } first) return null;
                element = first.Type;
            }
            return ArrayOf(element, array.Span) is { } arrayType ? BindArrayInitializer(initializer, arrayType) : null;
        }
        if (element is null || array.Lengths.Count != 1) return null;
        if (BindValue(array.Lengths[0]) is not { } length) return null;
        if (ConvertTo(length, CsTypes.Int, array.Lengths[0].Span) is not { } lengthValue) return null;
        return ArrayOf(element, array.Span) is { } type ? new BoundArrayCreation(type, lengthValue, Array.Empty<BoundExpression>()) : null;
    }

    private BoundExpression? BindArrayInitializer(InitializerExpression initializer, CsType arrayType)
    {
        if (arrayType.Element is not { } element) return null;
        var items = new List<BoundExpression>();
        foreach (var item in initializer.Items)
        {
            if (BindValue(item, element) is not { } value) return null;
            if (ConvertTo(value, element, item.Span) is not { } converted) return null;
            items.Add(converted);
        }
        return new BoundArrayCreation(arrayType, null, items);
    }

    private BoundExpression? BindElementAccess(ElementAccessExpression access)
    {
        if (access.Arguments.Count != 1)
        {
            Unsupported(access.Span, "only single index access is supported in scripts yet");
            return null;
        }
        if (BindValue(access.Target) is not { } target) return null;
        if (BindValue(access.Arguments[0].Value) is not { } index) return null;
        if (target.Type.Kind == CsTypeKind.Array)
        {
            if (ArrayIndex(index, access.Arguments[0].Span) is not { } position) return null;
            return new BoundArrayElement(target, position);
        }
        if (_symbols.ClassRefOf(target.Type) is not { } reference)
        {
            Error("CS0021", access.Span, $"cannot index a value of type {target.Type.Name}");
            return null;
        }
        string indexer = target.Type.Kind == CsTypeKind.String ? "Chars" : "Item";
        var getters = _symbols.PropertiesNamed(reference, indexer).Select(p => p.Getter).Where(g => g is { IsStatic: false }).Cast<MethodSymbol>().ToList();
        if (getters.Count == 0)
        {
            Error("CS0021", access.Span, $"cannot index a value of type {target.Type.Name}");
            return null;
        }
        var getter = Resolve(getters, new[] { index }, access.Span, indexer, out var converted);
        return getter is null ? null : new BoundCall(target, getter, converted, CallKindFor(getter, false));
    }

    private BoundExpression? ArrayIndex(BoundExpression index, TextSpan span) => index.Type.Kind switch
    {
        CsTypeKind.UInt or CsTypeKind.Long or CsTypeKind.ULong => NumericConvert(index, CsTypes.Int, span),
        _ => ConvertTo(index, CsTypes.Int, span),
    };

    private CsType? ArrayOf(CsType element, TextSpan span)
    {
        if (element.Kind == CsTypeKind.Void)
        {
            Error("CS0826", span, "an array cannot have void elements");
            return null;
        }
        var reference = new TypeRef { Code = Et.SzArray, Element = _symbols.RefOf(element) };
        return new CsType(CsTypeKind.Array, element.Name + "[]", -1, reference, element);
    }
}
