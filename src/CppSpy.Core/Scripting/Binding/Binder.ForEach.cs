namespace CppSpy.Core.Scripting.Binding;

public sealed partial class Binder
{
    private void BindArrayForEach(Syntax.ForEachStatement loop, BoundExpression array, CsType element, List<BoundStatement> output)
    {
        var arrayVar = new BoundVariable(NextId(), "$array", array.Type, VariableKind.Local, -1);
        var indexVar = new BoundVariable(NextId(), "$index", CsTypes.Int, VariableKind.Local, -1);
        _body!.Locals.Add(arrayVar);
        _body.Locals.Add(indexVar);
        var arrayRead = new BoundVariableAccess(arrayVar);
        var indexRead = new BoundVariableAccess(indexVar);
        var condition = new BoundBinary(BinaryOp.Less, indexRead, new BoundArrayLength(arrayRead), CsTypes.Bool);
        var increment = new BoundIncrement(indexRead, true, false);
        var forStatement = BindLoop(id =>
        {
            PushScope();
            var iteration = new List<BoundStatement>();
            var itemType = loop.Type is null ? element : ResolveType(loop.Type);
            if (itemType is not null)
            {
                var item = new BoundVariable(NextId(), loop.Name, itemType, VariableKind.Local, -1);
                var value = ExplicitOrImplicit(new BoundArrayElement(arrayRead, indexRead), itemType, loop.Span);
                DeclareLocal(item, loop.Span);
                _body.Locals.Add(item);
                if (value is not null) iteration.Add(new BoundLocalDeclaration(item, value));
            }
            iteration.Add(BindEmbedded(loop.Body));
            PopScope();
            return new BoundFor(id, new BoundStatement[] { new BoundLocalDeclaration(indexVar, new BoundLiteral(CsTypes.Int, 0)) }, condition, new BoundExpression[] { increment }, new BoundBlock(iteration));
        });
        output.Add(new BoundBlock(new BoundStatement[] { new BoundLocalDeclaration(arrayVar, array), forStatement }));
    }

    private void BindEnumerableForEach(Syntax.ForEachStatement loop, BoundExpression collection, List<BoundStatement> output)
    {
        var collectionRef = _symbols.ClassRefOf(collection.Type);
        var getEnumerator = collectionRef is null ? null : Instance(_symbols.MethodsNamed(collectionRef, "GetEnumerator"), 0);
        if (getEnumerator is null)
        {
            Error("CS1579", loop.Collection.Span, $"{collection.Type.Name} does not contain a public GetEnumerator method");
            return;
        }
        var enumeratorType = getEnumerator.ReturnType;
        var enumeratorRef = _symbols.ClassRefOf(enumeratorType);
        var moveNext = enumeratorRef is null ? null : Instance(_symbols.MethodsNamed(enumeratorRef, "MoveNext"), 0);
        var current = enumeratorRef is null ? null : _symbols.PropertiesNamed(enumeratorRef, "Current").FirstOrDefault()?.Getter;
        if (moveNext is null || current is null || moveNext.ReturnType.Kind != CsTypeKind.Bool)
        {
            Error("CS1579", loop.Collection.Span, $"{enumeratorType.Name} does not contain MoveNext and Current");
            return;
        }
        var enumeratorVar = new BoundVariable(NextId(), "$enumerator", enumeratorType, VariableKind.Local, -1);
        _body!.Locals.Add(enumeratorVar);
        var receiver = new BoundVariableAccess(enumeratorVar);
        var whileStatement = BindLoop(id =>
        {
            PushScope();
            var iteration = new List<BoundStatement>();
            var itemType = loop.Type is null ? current.ReturnType : ResolveType(loop.Type);
            if (itemType is not null)
            {
                var item = new BoundVariable(NextId(), loop.Name, itemType, VariableKind.Local, -1);
                var value = ExplicitOrImplicit(new BoundCall(receiver, current, Array.Empty<BoundExpression>(), CallKindFor(current, false)), itemType, loop.Span);
                DeclareLocal(item, loop.Span);
                _body.Locals.Add(item);
                if (value is not null) iteration.Add(new BoundLocalDeclaration(item, value));
            }
            iteration.Add(BindEmbedded(loop.Body));
            PopScope();
            var test = new BoundCall(receiver, moveNext, Array.Empty<BoundExpression>(), CallKindFor(moveNext, false));
            return new BoundWhile(id, test, new BoundBlock(iteration));
        });
        var statements = new List<BoundStatement>
        {
            new BoundLocalDeclaration(enumeratorVar, new BoundCall(collection, getEnumerator, Array.Empty<BoundExpression>(), CallKindFor(getEnumerator, false))),
        };
        var dispose = DisposeCall(receiver, enumeratorType);
        if (dispose is null) statements.Add(whileStatement);
        else
        {
            var disposeStatement = new BoundExpressionStatement(dispose);
            statements.Add(new BoundTry(new BoundBlock(new[] { whileStatement }), Array.Empty<BoundCatch>(), new BoundBlock(new BoundStatement[] { disposeStatement })));
        }
        output.Add(new BoundBlock(statements));
    }

    private BoundCall? DisposeCall(BoundVariableAccess receiver, CsType enumeratorType)
    {
        var enumeratorRef = _symbols.ClassRefOf(enumeratorType);
        if (enumeratorRef is not null && Instance(_symbols.MethodsNamed(enumeratorRef, "Dispose"), 0) is { } dispose)
            return new BoundCall(receiver, dispose, Array.Empty<BoundExpression>(), CallKindFor(dispose, false));
        if (_symbols.TypeDefinition("System.IDisposable") is not { } disposableDef) return null;
        if (_symbols.ByvalType(disposableDef) is not { } disposableRef || _symbols.Describe(disposableRef) is not { } disposable) return null;
        var disposeMethod = Instance(_symbols.MethodsNamed(disposableRef, "Dispose"), 0);
        if (disposeMethod is null || !enumeratorType.IsReference) return null;
        var cast = new BoundConversion(receiver, ConversionKind.Cast, disposable);
        return new BoundCall(cast, disposeMethod, Array.Empty<BoundExpression>(), CallKindFor(disposeMethod, false));
    }

    private static MethodSymbol? Instance(IReadOnlyList<MethodSymbol> methods, int parameters) =>
        methods.FirstOrDefault(m => !m.IsStatic && m.ParameterTypes.Count == parameters);
}
