using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class MethodPrepareTests
{
    [Fact]
    public void Bodies_include_only_methods_of_the_type_that_fit_the_view()
    {
        var fixture = new BindingFixture();
        int small = fixture.Method(fixture.Player, "Small", fixture.Void);
        int large = fixture.Method(fixture.Player, "Large", fixture.Void);
        int other = fixture.Method(fixture.Helper, "Other", fixture.Void);
        var program = fixture.Build();
        program.Image.Functions = new[] { (small, 16UL), (large, 1UL << 20), (other, 16UL) }
            .Select(entry => new Function { Addr = program.Methods[entry.Item1].Address, Size = entry.Item2, Name = "f" })
            .OrderBy(function => function.Addr).ToList();
        var decompiler = new MethodDecompiler(program);

        Assert.Equal([small], decompiler.BodiesOf(fixture.Player));
    }
}
