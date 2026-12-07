using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class TypeHierarchyTests
{
    private static HierarchyType Type(int index, int parent, bool isInterface = false, params int[] interfaces) =>
        new(index, parent, interfaces, isInterface);

    private static HierarchyMethod Method(int index, int type, string name, bool isVirtual = false, bool isStatic = false, bool isNewSlot = false, string signature = "") =>
        new(index, type, name, signature, isVirtual, isStatic, isNewSlot);

    [Fact]
    public void BasesWalkUpToTheRootAndDerivedTypesAreDirectChildren()
    {
        var hierarchy = new TypeHierarchy(new[] { Type(0, -1), Type(1, 0), Type(2, 1), Type(3, 0) }, Array.Empty<HierarchyMethod>());
        Assert.Equal(new[] { 1, 0 }, hierarchy.Bases(2));
        Assert.Empty(hierarchy.Bases(0));
        Assert.Equal(new[] { 1, 3 }, hierarchy.DerivedTypes(0));
        Assert.Equal(new[] { 2 }, hierarchy.DerivedTypes(1));
    }

    [Fact]
    public void ParentCyclesAndSelfParentsStopInsteadOfLooping()
    {
        var hierarchy = new TypeHierarchy(new[] { Type(0, 1), Type(1, 0), Type(2, 2), Type(3, 99) }, Array.Empty<HierarchyMethod>());
        Assert.Equal(new[] { 1 }, hierarchy.Bases(0));
        Assert.Equal(new[] { 0 }, hierarchy.Bases(1));
        Assert.Empty(hierarchy.Bases(2));
        Assert.Empty(hierarchy.Bases(3));
        Assert.Empty(hierarchy.DerivedTypes(2));
    }

    [Fact]
    public void InterfacesAreInheritedFromBasesAndFromInterfaces()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, -1, interfaces: 10), Type(1, 0, interfaces: 11), Type(10, -1, isInterface: true, interfaces: 12), Type(11, -1, isInterface: true), Type(12, -1, isInterface: true) },
            Array.Empty<HierarchyMethod>());
        Assert.Equal(new[] { 10, 12 }, hierarchy.Interfaces(0));
        Assert.Equal(new[] { 11, 10, 12 }, hierarchy.Interfaces(1));
    }

    [Fact]
    public void ImplementersIncludeDerivedClassesOfAnInterface()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, -1, interfaces: 10), Type(1, 0), Type(2, -1), Type(10, -1, isInterface: true) },
            Array.Empty<HierarchyMethod>());
        Assert.Equal(new[] { 0, 1 }, hierarchy.Implementers(10));
        Assert.Empty(hierarchy.Implementers(2));
    }

    [Fact]
    public void InterfaceCycleInDamagedMetadataTerminates()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, -1, interfaces: 1), Type(1, -1, isInterface: true, interfaces: 2), Type(2, -1, isInterface: true, interfaces: 1), Type(3, -1, interfaces: 77) },
            Array.Empty<HierarchyMethod>());
        Assert.Equal(new[] { 1, 2 }, hierarchy.Interfaces(0));
        Assert.Equal(new[] { 2, 1 }, hierarchy.Interfaces(1));
        Assert.Empty(hierarchy.Interfaces(3));
    }

    [Fact]
    public void VirtualMethodOverridesTheNearestBaseMethodWithTheSameSignature()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, -1), Type(1, 0), Type(2, 1) },
            new[]
            {
                Method(100, 0, "Tick", isVirtual: true, isNewSlot: true, signature: "5"),
                Method(101, 1, "Tick", isVirtual: true, signature: "5"),
                Method(102, 2, "Tick", isVirtual: true, signature: "5"),
            });
        Assert.Equal(100, hierarchy.OverriddenMethod(101));
        Assert.Equal(101, hierarchy.OverriddenMethod(102));
        Assert.Null(hierarchy.OverriddenMethod(100));
        Assert.Equal(new[] { 101 }, hierarchy.Overriders(100));
        Assert.Equal(new[] { 102 }, hierarchy.Overriders(101));
    }

    [Fact]
    public void NewSlotStaticAndDifferentSignatureAreNotOverrides()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, -1), Type(1, 0) },
            new[]
            {
                Method(100, 0, "Tick", isVirtual: true, signature: "5"),
                Method(101, 1, "Tick", isVirtual: true, isNewSlot: true, signature: "5"),
                Method(102, 1, "Tick", isVirtual: true, signature: "7"),
                Method(103, 1, "Tick", isStatic: true, signature: "5"),
                Method(104, 1, "Tick", isVirtual: false, signature: "5"),
            });
        Assert.Null(hierarchy.OverriddenMethod(101));
        Assert.Null(hierarchy.OverriddenMethod(102));
        Assert.Null(hierarchy.OverriddenMethod(103));
        Assert.Null(hierarchy.OverriddenMethod(104));
        Assert.Empty(hierarchy.Overriders(100));
    }

    [Fact]
    public void ClassMethodImplementsInterfaceMethodAndInheritedImplementationIsFound()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, -1, interfaces: 10), Type(1, 0), Type(10, -1, isInterface: true) },
            new[]
            {
                Method(200, 10, "Run", isVirtual: true, signature: ""),
                Method(201, 0, "Run", isVirtual: true, isNewSlot: true, signature: ""),
            });
        Assert.Equal(200, hierarchy.OverriddenMethod(201));
        Assert.Equal(new[] { 201 }, hierarchy.Overriders(200));
        Assert.Equal(new[] { 0, 1 }, hierarchy.Implementers(10));
    }

    [Fact]
    public void OverrideChainBetweenMethodsInACycleIsNotFollowedForever()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, 1), Type(1, 0) },
            new[]
            {
                Method(300, 0, "Tick", isVirtual: true, signature: "1"),
                Method(301, 1, "Tick", isVirtual: true, signature: "1"),
            });
        Assert.Equal(301, hierarchy.OverriddenMethod(300));
        Assert.Equal(300, hierarchy.OverriddenMethod(301));
        Assert.Equal(new[] { 300 }, hierarchy.Overriders(301));
    }

    [Fact]
    public void DuplicateMethodIndexesAreIgnored()
    {
        var hierarchy = new TypeHierarchy(
            new[] { Type(0, -1), Type(0, -1) },
            new[] { Method(5, 0, "A"), Method(5, 0, "A") });
        Assert.Equal(new[] { 5 }, hierarchy.MethodsOf(0));
    }
}
