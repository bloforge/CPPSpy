using System.Text;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Runtime;
using static CppSpy.Core.Tests.ScriptEmitFixtures;

namespace CppSpy.Core.Tests;

public class CodeGeneratorSlotTests
{
    private const ulong Initializer = 0x700000;
    private static readonly CsType StringType = new(CsTypeKind.String, "string", 1, null, null);

    private static CompiledMethod Emit(BoundMethod method, RecordingDataArea? data = null, FakeScriptRuntime? runtime = null)
    {
        var result = CodeGenerator.Emit(method, runtime ?? new FakeScriptRuntime { MetadataInitializer = Initializer }, new EmitOptions { Data = data });
        Assert.True(result.IsOk, result.Error);
        return result.Value!;
    }

    private static BoundMethod ReturnsText(string text) => Method("Text", StringType, [], [], new BoundReturn(new BoundLiteral(StringType, text)));

    [Fact]
    public void A_slot_is_initialized_before_it_is_read()
    {
        var compiled = Emit(ReturnsText("hi"));

        int call = Assert.Single(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Initializer).WordIndex;
        int read = Assert.Single(compiled.Fixups, fixup => fixup.Kind == FixupKind.LoadPageOffset).WordIndex;
        Assert.True(call < read);
    }

    [Fact]
    public void Every_slot_is_initialized_once()
    {
        var text = new BoundLiteral(StringType, "hi");
        var method = Method("Twice", StringType, [], [], new BoundExpressionStatement(text), new BoundExpressionStatement(new BoundLiteral(StringType, "other")), new BoundReturn(text));

        Assert.Equal(2, Emit(method).Fixups.Count(fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Initializer));
    }

    [Fact]
    public void Later_calls_skip_the_initialization_through_a_flag()
    {
        var data = new RecordingDataArea();
        var lines = Listing(Emit(ReturnsText("hi"), data));

        Assert.Contains(data.Items, item => item.Length == 8 && item.All(value => value == 0));
        Assert.Contains(lines, line => line.StartsWith("cbnz x9", StringComparison.Ordinal));
        Assert.Contains("str x10, [x9]", lines);
    }

    [Fact]
    public void A_method_without_slots_has_no_initialization()
    {
        var compiled = Emit(Method("Number", CsTypes.Int, [], [], new BoundReturn(Int(5))), new RecordingDataArea());

        Assert.DoesNotContain(compiled.Fixups, fixup => fixup.Value == (long)Initializer);
    }

    [Fact]
    public void Text_the_game_does_not_have_is_created_from_the_data_area()
    {
        var data = new RecordingDataArea();
        var runtime = new FakeScriptRuntime { Literals = _ => Result<ulong>.Fail("string literal not found in the binary") };

        var compiled = Emit(ReturnsText("new text \u00e9"), data, runtime);

        Assert.Contains(data.Items, item => item.SequenceEqual(Encoding.UTF8.GetBytes("new text \u00e9\0")));
        Assert.Contains(compiled.Fixups, fixup => fixup.Kind == FixupKind.Call && fixup.Value == (long)Helper(ScriptRuntimeHelper.StringNew));
    }

    [Fact]
    public void A_null_string_is_zero()
    {
        var compiled = Emit(Method("None", StringType, [], [], new BoundReturn(new BoundLiteral(StringType, null))));

        Assert.DoesNotContain(compiled.Fixups, fixup => fixup.Kind == FixupKind.PageAddress);
    }
}
