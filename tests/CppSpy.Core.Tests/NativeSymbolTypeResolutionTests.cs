using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class NativeSymbolTypeResolutionTests
{
    [Fact]
    public void FunctionRetainsDistinctAlternateNames()
    {
        var function = new Function
        {
            Addr = 0x1000,
            Size = 0x20,
            Name = "Namespace.Player$$Update",
            Demangled = "Namespace.Player.Update"
        };

        function.AddAlias("Namespace.Player$$Update");
        function.AddAlias("Namespace.Player.Update");
        function.AddAlias("Namespace.Player<T>.Update");
        function.AddAlias("Namespace.Player<T>.Update");

        Assert.Equal("Namespace.Player.Update", function.DisplayName);
        Assert.Equal(["Namespace.Player<T>.Update"], function.Aliases);
    }

    [Fact]
    public void AddressResolverFindsAlternateIl2CppNames()
    {
        var function = new Function
        {
            Addr = 0x1234,
            Size = 0x20,
            Name = "Namespace.Player$$Update"
        };
        function.AddAlias("Namespace.Player<T>.Update");

        var image = new BinaryImage
        {
            Path = "aliases.so",
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = Array.Empty<byte>(),
            Functions = [function]
        };

        var result = AddressResolver.Resolve(image, "Namespace.Player<T>.Update");

        Assert.True(result.IsOk);
        Assert.Equal(0x1234UL, result.Unwrap());
    }

    [Fact]
    public void SearchIndexIncludesAlternateFunctionNames()
    {
        var function = new Function
        {
            Addr = 0x1234,
            Size = 0x20,
            Name = "Namespace.Player$Update",
            Demangled = "Namespace.Player.Update"
        };
        function.AddAlias("Namespace.Player<T>.Update");

        var image = new BinaryImage
        {
            Path = "aliases.so",
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = Array.Empty<byte>(),
            Functions = [function]
        };

        using var index = new SearchIndex();
        index.Build(image, includeInstructions: false, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains(index.Search("Player<T>.Update", new HashSet<HitKind> { HitKind.Symbol }),
            hit => hit.Addr == 0x1234 && hit.Text == "Namespace.Player<T>.Update");
    }

    [Fact]
    public void DoublePrecisionOperationsRefineNativeFloatRegisterParameters()
    {
        var parameter = new Var(RegClass.Float, 0)
        {
            Name = "f0",
            Type = CsType.Unknown,
            Bits = 32
        };
        var destination = new Var(RegClass.Float, 1);
        var function = new IrFunction { Addr = 0x1000, End = 0x1008 };
        var block = new Block(0x1000);
        block.Stmts.Add(new Assign(destination,
            new FBin(FOp.Add, new VarRef(parameter), new FConst(1.0, true), true)));
        function.Blocks.Add(block);

        var context = new LoweringContext
        {
            Env = null!,
            Fn = function,
            Method = null!,
            Sig = null!,
            IsNative = true
        };
        context.Types[parameter] = CsType.Unknown;

        Assert.True(Il2CppLowering.InferTypes(context));
        Assert.Equal(CsType.Double, context.Types[parameter]);
    }

    [Fact]
    public void GenericInstantiationIsMatchedToItsMethodDefinition()
    {
        var variants = new Dictionary<ulong, List<GenericMethodInfo>>
        {
            [0x1234] =
            [
                GenericMethod(specIndex: 1, methodDefIndex: 7),
                GenericMethod(specIndex: 2, methodDefIndex: 8)
            ]
        };

        var resolved = MethodLifter.ResolveGenericMethod(variants, 0x1234, 8);

        Assert.NotNull(resolved);
        Assert.Equal(2, resolved.SpecIndex);
        Assert.Equal(8, resolved.MethodDefIndex);
    }

    [Fact]
    public void GenericInstantiationIsNotAppliedToAnUnrelatedMethodAtSharedAddress()
    {
        var variants = new Dictionary<ulong, List<GenericMethodInfo>>
        {
            [0x1234] = [GenericMethod(specIndex: 1, methodDefIndex: 7)]
        };

        Assert.Null(MethodLifter.ResolveGenericMethod(variants, 0x1234, 8));
    }

    [Fact]
    public void MultipleInstantiationsForOneMethodRemainAmbiguous()
    {
        var variants = new Dictionary<ulong, List<GenericMethodInfo>>
        {
            [0x1234] =
            [
                GenericMethod(specIndex: 1, methodDefIndex: 7),
                GenericMethod(specIndex: 2, methodDefIndex: 7)
            ]
        };

        Assert.Null(MethodLifter.ResolveGenericMethod(variants, 0x1234, 7));
    }

    [Fact]
    public void SharedNativeAddressOnlyResolvesWhenOneManagedMethodOwnsIt()
    {
        var unique = new Dictionary<ulong, List<int>> { [0x1234] = [7] };
        var shared = new Dictionary<ulong, List<int>> { [0x1234] = [7, 8] };

        Assert.Equal(7, MethodLifter.ResolveUniqueMethod(unique, 0x1234));
        Assert.Null(MethodLifter.ResolveUniqueMethod(shared, 0x1234));
        Assert.Null(MethodLifter.ResolveUniqueMethod(shared, 0x9999));
    }

    private static GenericMethodInfo GenericMethod(int specIndex, int methodDefIndex) => new()
    {
        SpecIndex = specIndex,
        MethodDefIndex = methodDefIndex,
        ClassArgs = Array.Empty<TypeRef>(),
        MethodArgs = Array.Empty<TypeRef>(),
        Address = 0x1234
    };
}
