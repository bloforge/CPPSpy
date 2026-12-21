using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Tests;

public class ScriptSymbolsReceiverTests
{
    [Fact]
    public void Receiver_of_a_number_is_its_system_value_type()
    {
        var fixture = new BindingFixture();
        var receiver = fixture.Symbols().ReceiverOf(CsTypes.Int);

        Assert.NotNull(receiver);
        Assert.Equal(fixture.SystemInt32, receiver.TypeDef);
        Assert.Equal(Et.ValueType, receiver.Code);
    }

    [Fact]
    public void Receiver_of_a_string_stays_the_string_class()
    {
        var fixture = new BindingFixture();
        var symbols = fixture.Symbols();
        var text = symbols.StringType!;

        Assert.Equal(symbols.ClassRefOf(text)!.TypeDef, symbols.ReceiverOf(text)!.TypeDef);
        Assert.Equal(fixture.SystemString, symbols.ReceiverOf(text)!.TypeDef);
    }
}
