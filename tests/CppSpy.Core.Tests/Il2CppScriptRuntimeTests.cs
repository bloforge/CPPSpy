using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Tests;

public class Il2CppScriptRuntimeTests
{
    private const string VtableUnknown = "vtable offset is not detected for this build";
    private const int DetectedVtableStart = 0x138;

    private static ScriptRuntimeFixture Fixture() => new ScriptRuntimeFixture().Build();

    [Fact]
    public void MethodAddressReturnsTheCodeAddressOfTheMethod()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(0x2000UL, runtime.MethodAddress(ScriptRuntimeFixture.MethodRun).Value);
    }

    [Fact]
    public void MethodAddressFailsWhenTheMethodHasNoCode()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("method has no code address", runtime.MethodAddress(ScriptRuntimeFixture.MethodAct).Error);
    }

    [Fact]
    public void MethodAddressFailsForAnIndexOutsideTheMethodTable()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("method index out of range", runtime.MethodAddress(99).Error);
    }

    [Fact]
    public void MethodInfoSlotReadsTheUsageSlotOfTheMethod()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(ScriptRuntimeFixture.Slots, runtime.MethodInfoSlot(ScriptRuntimeFixture.MethodRun).Value);
    }

    [Fact]
    public void MetadataInitializerIsTheFunctionThatMethodsCallWithTheirSlots()
    {
        Assert.Equal(ScriptRuntimeFixture.Initializer, Fixture().Runtime().MetadataInitializer);
    }

    [Fact]
    public void SlotsAreNotUsedWhenTheirInitializerIsUnknown()
    {
        var fixture = Fixture();
        fixture.ReplaceRunCode(initializations: 2);
        var runtime = fixture.Runtime();

        Assert.Null(runtime.MetadataInitializer);
        Assert.Contains("the function that fills it was not found", runtime.MethodInfoSlot(ScriptRuntimeFixture.MethodRun).Error, StringComparison.Ordinal);
        Assert.False(runtime.StringLiteralSlot("hello").IsOk);
    }

    [Fact]
    public void MethodInfoSlotFailsWhenTheGameNeverReferencesTheMethod()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("method info slot not found", runtime.MethodInfoSlot(ScriptRuntimeFixture.MethodVirt).Error);
    }

    [Fact]
    public void GenericMethodAddressFailsForAnUnknownInstance()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("generic method instance has no code address", runtime.GenericMethodAddress(7).Error);
    }

    [Fact]
    public void TypeInfoSlotFindsTheSlotOfAClassByItsName()
    {
        var runtime = Fixture().Runtime();
        var type = new TypeRef { Code = CppSpy.Core.Il2Cpp.Et.Class, TypeDef = ScriptRuntimeFixture.ClassEnumerator };
        Assert.Equal(ScriptRuntimeFixture.Slots + 8, runtime.TypeInfoSlot(type).Value);
    }

    [Fact]
    public void TypeInfoSlotFailsForAClassWithoutASlot()
    {
        var runtime = Fixture().Runtime();
        var type = new TypeRef { Code = CppSpy.Core.Il2Cpp.Et.Class, TypeDef = ScriptRuntimeFixture.ClassBox };
        Assert.Equal("type info slot not found", runtime.TypeInfoSlot(type).Error);
    }

    [Fact]
    public void StringLiteralSlotFindsTheLiteralByItsText()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(0, runtime.StringLiteralIndex("hello").Value);
        Assert.Equal(ScriptRuntimeFixture.Slots + 16, runtime.StringLiteralSlot("hello").Value);
    }

    [Fact]
    public void StringLiteralLookupFailsForTextThatIsNotInTheBinary()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("string literal not found in the binary", runtime.StringLiteralSlot("bye").Error);
    }

    [Fact]
    public void FieldOffsetIncludesTheObjectHeader()
    {
        var fixture = Fixture();
        fixture.SetFieldOffsets(ScriptRuntimeFixture.ClassEnumerator, 16, 20);
        Assert.Equal(16, fixture.Runtime().FieldOffset(ScriptRuntimeFixture.FieldX).Value);
    }

    [Fact]
    public void FieldOffsetRefusesConstantFields()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("constant field has no storage", runtime.FieldOffset(ScriptRuntimeFixture.FieldConst).Error);
    }

    [Fact]
    public void FieldOffsetRefusesFieldsOfGenericDefinitions()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("field of a generic type needs an instance layout", runtime.FieldOffset(ScriptRuntimeFixture.FieldV).Error);
    }

    [Fact]
    public void FieldOffsetFailsForAnUnknownField()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("field index out of range", runtime.FieldOffset(50).Error);
    }

    [Fact]
    public void StaticFieldsOffsetReadsTheLoadInTheExport()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(0x98, runtime.StaticFieldsOffset().Value);
    }

    [Fact]
    public void StaticFieldsOffsetFollowsAnotherBuildsExport()
    {
        var fixture = Fixture();
        fixture.ReplaceExportCode(0xF9405C00u, 0xD65F03C0u);
        Assert.Equal(0xB8, fixture.Runtime().StaticFieldsOffset().Value);
    }

    [Fact]
    public void StaticFieldsOffsetFailsForAnUnknownExportShape()
    {
        var fixture = Fixture();
        fixture.ReplaceExportCode(0xD65F03C0u, 0xD65F03C0u);
        Assert.Equal("static field data export has an unknown shape", fixture.Runtime().StaticFieldsOffset().Error);
    }

    [Fact]
    public void StaticFieldsOffsetFailsWithoutTheExport()
    {
        var fixture = Fixture();
        fixture.RemoveExport("il2cpp_class_get_static_field_data");
        Assert.Equal("static field data export not found", fixture.Runtime().StaticFieldsOffset().Error);
    }

    [Fact]
    public void RuntimeHelperReturnsTheExportInCode()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(ScriptRuntimeFixture.HelperCode, runtime.RuntimeHelper(ScriptRuntimeHelper.ObjectNew).Value);
    }

    [Fact]
    public void RuntimeHelperFailsForAnExportOutsideCode()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("runtime export il2cpp_value_box is not code", runtime.RuntimeHelper(ScriptRuntimeHelper.ValueBox).Error);
    }

    [Fact]
    public void RuntimeHelperFailsWhenTheExportIsMissing()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("runtime export il2cpp_string_new not found", runtime.RuntimeHelper(ScriptRuntimeHelper.StringNew).Error);
    }

    [Fact]
    public void ValueTypeLayoutOfAPrimitiveIsItsNaturalSize()
    {
        var runtime = Fixture().Runtime();
        var int32 = runtime.ValueTypeLayout(new TypeRef { Code = CppSpy.Core.Il2Cpp.Et.I4 }).Value;
        var double64 = runtime.ValueTypeLayout(new TypeRef { Code = CppSpy.Core.Il2Cpp.Et.R8 }).Value;
        Assert.Equal(new ScriptValueLayout(4, 4, true), int32);
        Assert.Equal(new ScriptValueLayout(8, 8, true), double64);
    }

    [Fact]
    public void ValueTypeLayoutRefusesReferenceTypes()
    {
        var runtime = Fixture().Runtime();
        var type = new TypeRef { Code = CppSpy.Core.Il2Cpp.Et.Class, TypeDef = ScriptRuntimeFixture.ClassEnumerator };
        Assert.Equal("type is not a value type", runtime.ValueTypeLayout(type).Error);
    }

    [Fact]
    public void VirtualEntryOffsetIsTheDetectedVtableStartPlusTheSlotScaledBy16()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(DetectedVtableStart + 2 * 16, runtime.VirtualEntryOffset(ScriptRuntimeFixture.MethodVirt).Value);
    }

    [Fact]
    public void VirtualEntryOffsetFailsWhenTheVtableCannotBeDetected()
    {
        var fixture = Fixture();
        fixture.ReplaceVirtualCode(ArmWords.Ret);
        Assert.Equal(VtableUnknown, fixture.Runtime().VirtualEntryOffset(ScriptRuntimeFixture.MethodVirt).Error);
    }

    [Fact]
    public void VirtualEntryOffsetRefusesMethodsWithoutASlot()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("method has no vtable slot", runtime.VirtualEntryOffset(ScriptRuntimeFixture.MethodRun).Error);
    }

    [Fact]
    public void VirtualEntryOffsetRefusesInterfaceMethods()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("interface method needs an interface entry", runtime.VirtualEntryOffset(ScriptRuntimeFixture.MethodAct).Error);
    }

    [Fact]
    public void InterfaceEntryOffsetRequiresAnImplementingType()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("type does not implement the interface", runtime.InterfaceEntryOffset(ScriptRuntimeFixture.ClassEnumerator, ScriptRuntimeFixture.MethodAct).Error);
    }

    [Fact]
    public void InterfaceEntryOffsetAddsTheInterfaceOffsetToTheDetectedVtableStart()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(DetectedVtableStart + 4 * 16, runtime.InterfaceEntryOffset(ScriptRuntimeFixture.ClassImplementer, ScriptRuntimeFixture.MethodAct).Value);
    }

    [Fact]
    public void InterfaceEntryOffsetFailsWhenTheVtableCannotBeDetected()
    {
        var fixture = Fixture();
        fixture.ReplaceVirtualCode(ArmWords.Ret);
        Assert.Equal(VtableUnknown, fixture.Runtime().InterfaceEntryOffset(ScriptRuntimeFixture.ClassImplementer, ScriptRuntimeFixture.MethodAct).Error);
    }

    [Fact]
    public void InterfaceEntryOffsetRefusesClassMethods()
    {
        var runtime = Fixture().Runtime();
        Assert.Equal("method is not an interface method", runtime.InterfaceEntryOffset(ScriptRuntimeFixture.ClassImplementer, ScriptRuntimeFixture.MethodRun).Error);
    }

    [Theory]
    [InlineData(ScriptRuntimeHelper.DomainGet)]
    [InlineData(ScriptRuntimeHelper.DomainAssemblyOpen)]
    [InlineData(ScriptRuntimeHelper.AssemblyGetImage)]
    [InlineData(ScriptRuntimeHelper.ClassFromName)]
    [InlineData(ScriptRuntimeHelper.ClassGetMethodFromName)]
    [InlineData(ScriptRuntimeHelper.ResolveIcall)]
    [InlineData(ScriptRuntimeHelper.ClassGetType)]
    [InlineData(ScriptRuntimeHelper.TypeGetObject)]
    public void LookupHelpersResolveToTheirExports(ScriptRuntimeHelper helper)
    {
        var runtime = Fixture().Runtime();
        Assert.Equal(ScriptRuntimeFixture.HelperCode, runtime.RuntimeHelper(helper).Value);
    }

    [Fact]
    public void LookupHelperFailsWhenTheExportIsMissing()
    {
        var fixture = Fixture();
        fixture.RemoveExport("il2cpp_class_from_name");
        Assert.Equal("runtime export il2cpp_class_from_name not found", fixture.Runtime().RuntimeHelper(ScriptRuntimeHelper.ClassFromName).Error);
    }

    [Fact]
    public void FmodResolvesToTheImportedPltStub()
    {
        var fixture = Fixture();
        fixture.Import("fmod", 0x1500);
        Assert.Equal(0x1500UL, fixture.Runtime().RuntimeHelper(ScriptRuntimeHelper.Fmod).Value);
    }

    [Fact]
    public void FmodfResolvesToTheImportedPltStub()
    {
        var fixture = Fixture();
        fixture.Import("fmodf", 0x1510);
        Assert.Equal(0x1510UL, fixture.Runtime().RuntimeHelper(ScriptRuntimeHelper.Fmodf).Value);
    }

    [Fact]
    public void FmodFailsWhenTheBinaryDoesNotImportIt()
    {
        var fixture = Fixture();
        fixture.Import("fmodf", 0x1510);
        Assert.Equal("runtime import fmod not found", fixture.Runtime().RuntimeHelper(ScriptRuntimeHelper.Fmod).Error);
    }
}
