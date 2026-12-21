using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Tests;

public class Il2CppScriptLookupTests
{
    private static readonly ScriptRuntimeHelper[] ClassHelpers =
    [
        ScriptRuntimeHelper.DomainGet,
        ScriptRuntimeHelper.DomainAssemblyOpen,
        ScriptRuntimeHelper.AssemblyGetImage,
        ScriptRuntimeHelper.ClassFromName,
    ];

    private static ScriptRuntimeFixture Fixture() => new ScriptRuntimeFixture().Build();

    [Fact]
    public void ClassLookupOpensTheImageThenFindsTheClassByNamespaceAndName()
    {
        var lookup = Fixture().Runtime().PlanClassLookup(ScriptRuntimeFixture.ClassEnumerator).Value!;
        Assert.Equal(ClassHelpers, lookup.Steps.Select(step => step.Helper).ToArray());
        Assert.Equal(["Assembly-CSharp", "Game", "Enumerator"], lookup.Texts);
    }

    [Fact]
    public void ClassLookupPassesTheImageFromEachStepToTheNext()
    {
        var lookup = Fixture().Runtime().PlanClassLookup(ScriptRuntimeFixture.ClassEnumerator).Value!;
        Assert.Equal(new RuntimeLookupArgument[] { RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(0) }, lookup.Steps[1].Arguments);
        Assert.Equal(new RuntimeLookupArgument[] { RuntimeLookupArgument.Previous }, lookup.Steps[2].Arguments);
        Assert.Equal(new RuntimeLookupArgument[] { RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(1), RuntimeLookupArgument.Text(2) }, lookup.Steps[3].Arguments);
    }

    [Fact]
    public void ClassLookupFailsForAGenericDefinition()
    {
        Assert.Equal("generic type lookup is not supported", Fixture().Runtime().PlanClassLookup(ScriptRuntimeFixture.ClassBox).Error);
    }

    [Fact]
    public void ClassLookupFindsANestedTypeFromItsByvalTypePointer()
    {
        var lookup = Fixture().Runtime().PlanClassLookup(ScriptRuntimeFixture.ClassNested).Value!;
        Assert.Equal(new[] { ScriptRuntimeHelper.ClassFromType }, lookup.Steps.Select(step => step.Helper).ToArray());
        Assert.Equal(new[] { RuntimeLookupArgument.Pointer(ScriptRuntimeFixture.TypeBlocks + ScriptRuntimeFixture.BlockClassNested * 16) }, lookup.Steps[0].Arguments);
        Assert.Empty(lookup.Texts);
    }

    [Fact]
    public void ClassLookupFailsForAnIndexOutsideTheTypeTable()
    {
        Assert.Equal("type index out of range", Fixture().Runtime().PlanClassLookup(99).Error);
    }

    [Fact]
    public void ClassLookupFailsWhenAHelperExportIsMissing()
    {
        var fixture = Fixture();
        fixture.RemoveExport("il2cpp_domain_get");
        Assert.Equal("runtime export il2cpp_domain_get not found", fixture.Runtime().PlanClassLookup(ScriptRuntimeFixture.ClassEnumerator).Error);
    }

    [Fact]
    public void MethodLookupFindsTheMethodOnItsClassByNameAndArgumentCount()
    {
        var lookup = Fixture().Runtime().PlanMethodLookup(ScriptRuntimeFixture.MethodVirt).Value!;
        var last = lookup.Steps[^1];
        Assert.Equal(ScriptRuntimeHelper.ClassGetMethodFromName, last.Helper);
        Assert.Equal(new RuntimeLookupArgument[] { RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(3), RuntimeLookupArgument.Integer(0) }, last.Arguments);
        Assert.Equal("Virt", lookup.Texts[^1]);
        Assert.Equal(ClassHelpers.Length + 1, lookup.Steps.Count);
    }

    [Fact]
    public void MethodLookupSearchesTheClassForAnOverloadByItsToken()
    {
        var lookup = Fixture().Runtime().PlanMethodLookup(ScriptRuntimeFixture.MethodRun).Value!;
        Assert.Equal(0x06000001u, lookup.MethodToken);
        Assert.Equal(ClassHelpers, lookup.Steps.Select(step => step.Helper).ToArray());
    }

    [Fact]
    public void MethodLookupFailsForAnIndexOutsideTheMethodTable()
    {
        Assert.Equal("method index out of range", Fixture().Runtime().PlanMethodLookup(99).Error);
    }

    [Fact]
    public void IcallLookupResolvesTheNameThroughResolveIcall()
    {
        var lookup = Fixture().Runtime().PlanIcallLookup("UnityEngine.Transform::get_position").Value!;
        Assert.Equal(ScriptRuntimeHelper.ResolveIcall, lookup.Steps.Single().Helper);
        Assert.Equal(new RuntimeLookupArgument[] { RuntimeLookupArgument.Text(0) }, lookup.Steps.Single().Arguments);
        Assert.Equal(["UnityEngine.Transform::get_position"], lookup.Texts);
    }

    [Fact]
    public void IcallLookupFailsForAnEmptyName()
    {
        Assert.Equal("icall name is empty", Fixture().Runtime().PlanIcallLookup("").Error);
    }

    [Fact]
    public void IcallLookupFailsWhenResolveIcallIsMissing()
    {
        var fixture = Fixture();
        fixture.RemoveExport("il2cpp_resolve_icall");
        Assert.Equal("runtime export il2cpp_resolve_icall not found", fixture.Runtime().PlanIcallLookup("A.B::C").Error);
    }

    [Fact]
    public void GenericInstanceFieldOffsetUsesTheLayoutOfTheInstance()
    {
        var instance = new TypeRef { Code = Et.GenericInst, TypeDef = ScriptRuntimeFixture.ClassBox, Args = [new TypeRef { Code = Et.I4 }] };
        Assert.Equal(0x10, Fixture().Runtime().FieldOffset(instance, ScriptRuntimeFixture.FieldV).Value);
    }

    [Fact]
    public void FieldOffsetWithAnInstanceFallsBackToTheMetadataForAPlainClass()
    {
        var instance = new TypeRef { Code = Et.Class, TypeDef = ScriptRuntimeFixture.ClassEnumerator };
        Assert.Equal(16, Fixture().Runtime().FieldOffset(instance, ScriptRuntimeFixture.FieldX).Value);
    }

    [Fact]
    public void GenericInstanceFieldOffsetFailsForAnOpenDefinitionWithoutArguments()
    {
        var instance = new TypeRef { Code = Et.GenericInst, TypeDef = ScriptRuntimeFixture.ClassBox };
        Assert.Equal("field of a generic type needs an instance layout", Fixture().Runtime().FieldOffset(instance, ScriptRuntimeFixture.FieldV).Error);
    }

    [Fact]
    public void GenericInstanceFieldOffsetFailsForAFieldOfAnotherType()
    {
        var instance = new TypeRef { Code = Et.GenericInst, TypeDef = ScriptRuntimeFixture.ClassBox, Args = [new TypeRef { Code = Et.I4 }] };
        Assert.Equal("field is not an instance field of the generic instance", Fixture().Runtime().FieldOffset(instance, ScriptRuntimeFixture.FieldX).Error);
    }

    [Fact]
    public void GenericValueTypeInstanceFieldOffsetIsNotSupported()
    {
        var instance = new TypeRef { Code = Et.ValueType, TypeDef = ScriptRuntimeFixture.ClassBox, Args = [new TypeRef { Code = Et.I4 }] };
        Assert.Equal("value type generic instance fields are not supported", Fixture().Runtime().FieldOffset(instance, ScriptRuntimeFixture.FieldV).Error);
    }

    [Fact]
    public void StaticDataLookupReadsTheStaticBlockOfAClassWithStaticFields()
    {
        var lookup = Fixture().Runtime().PlanStaticDataLookup(ScriptRuntimeFixture.ClassImplementer).Value!;
        Assert.Equal(ClassHelpers.Append(ScriptRuntimeHelper.ClassGetStaticFieldData).ToArray(), lookup.Steps.Select(step => step.Helper).ToArray());
        Assert.Equal(new RuntimeLookupArgument[] { RuntimeLookupArgument.Previous }, lookup.Steps[^1].Arguments);
        Assert.Equal(["Assembly-CSharp", "Game", "Implementer"], lookup.Texts);
    }

    [Fact]
    public void StaticDataLookupFailsForATypeWithoutStaticFields()
    {
        Assert.Equal("type has no static fields", Fixture().Runtime().PlanStaticDataLookup(ScriptRuntimeFixture.ClassEnumerator).Error);
    }

    [Fact]
    public void StaticDataLookupFailsForAnIndexOutsideTheTypeTable()
    {
        Assert.Equal("type index out of range", Fixture().Runtime().PlanStaticDataLookup(99).Error);
    }

    [Fact]
    public void StaticDataLookupFailsWhenTheStaticDataExportIsMissing()
    {
        var fixture = Fixture();
        fixture.RemoveExport("il2cpp_class_get_static_field_data");
        Assert.Equal("runtime export il2cpp_class_get_static_field_data not found", fixture.Runtime().PlanStaticDataLookup(ScriptRuntimeFixture.ClassImplementer).Error);
    }

    [Fact]
    public void ObjectGetVirtualMethodAndClassFromTypeResolveToTheirExports()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(ScriptRuntimeFixture.VirtualCode, runtime.RuntimeHelper(ScriptRuntimeHelper.ObjectGetVirtualMethod).Value);
        Assert.Equal(ScriptRuntimeFixture.HelperCode, runtime.RuntimeHelper(ScriptRuntimeHelper.ClassFromType).Value);
    }

    [Fact]
    public void InstanceMethodLookupFailsForAnOpenInstanceWithoutArguments()
    {
        var instance = new TypeRef { Code = Et.GenericInst, TypeDef = ScriptRuntimeFixture.ClassBox };
        Assert.Equal("open generic instance has no class", Fixture().Runtime().PlanInstanceMethodLookup(instance, ScriptRuntimeFixture.MethodBoxRun).Error);
    }

    [Fact]
    public void InstanceMethodLookupFailsForAMethodOfAnotherType()
    {
        var instance = new TypeRef { Code = Et.GenericInst, TypeDef = ScriptRuntimeFixture.ClassBox, Args = [new TypeRef { Code = Et.I4 }] };
        Assert.Equal("method is not a member of the generic instance", Fixture().Runtime().PlanInstanceMethodLookup(instance, ScriptRuntimeFixture.MethodVirt).Error);
    }

    [Fact]
    public void InstanceMethodLookupFailsForAnInstanceThatTheBinaryDoesNotContain()
    {
        var instance = new TypeRef { Code = Et.GenericInst, TypeDef = ScriptRuntimeFixture.ClassBox, Args = [new TypeRef { Code = Et.I4 }] };
        Assert.Equal("generic instance is not in the binary", Fixture().Runtime().PlanInstanceMethodLookup(instance, ScriptRuntimeFixture.MethodBoxRun).Error);
    }

    [Fact]
    public void InstanceMethodLookupFailsForAMethodIndexOutsideTheMethodTable()
    {
        var instance = new TypeRef { Code = Et.GenericInst, TypeDef = ScriptRuntimeFixture.ClassEnumerator, Args = [new TypeRef { Code = Et.I4 }] };
        Assert.Equal("method index out of range", Fixture().Runtime().PlanInstanceMethodLookup(instance, 99).Error);
    }

    [Fact]
    public void InterfaceMethodLookupFindsTheMethodOnTheInterfaceClass()
    {
        var lookup = Fixture().Runtime().PlanMethodLookup(ScriptRuntimeFixture.MethodAct).Value!;
        Assert.Equal(["Assembly-CSharp", "Game", "IThing", "Act"], lookup.Texts);
        Assert.Equal(new RuntimeLookupArgument[] { RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(3), RuntimeLookupArgument.Integer(0) }, lookup.Steps[^1].Arguments);
    }
}
