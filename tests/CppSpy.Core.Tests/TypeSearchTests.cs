using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class TypeSearchTests
{
    [Fact]
    public void FindsMethodByAddress()
    {
        var fixture = new BindingFixture();
        int method = fixture.Method(fixture.Player, "Heal", fixture.Void);
        var program = fixture.Build();
        string query = "0x" + program.Methods[method].Address.ToString("X");

        var hits = ExplorerBuilder.SearchTypes(program, query);

        Assert.Contains(hits, node => node.Tag is MethodTag { Method: var found } && found == method);
    }

    [Fact]
    public void PlainHexTextDoesNotMatchAddresses()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Heal", fixture.Void);
        var program = fixture.Build();

        Assert.DoesNotContain(ExplorerBuilder.SearchTypes(program, "200"), node => node.Tag is MethodTag);
    }
}
