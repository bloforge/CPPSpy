namespace CppSpy.Core.Tests;

public class StableNamesTests
{
    [Fact]
    public void Obfuscated_accessors_are_named_after_their_own_type()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "\u0e01\u0e02", fixture.Void);
        int getter = fixture.Method(fixture.Helper, "\u0e03\u0e04", fixture.Int);
        fixture.Property(fixture.Helper, "\u0e05", getter, -1);
        var program = fixture.Build();

        var named = program.Methods.Where(method => program.Names.Method(method.Index).Contains("_get", StringComparison.Ordinal)).ToList();

        Assert.Equal("Helper", program.Types[Assert.Single(named).TypeIndex].Name);
    }

    [Fact]
    public void Names_read_from_many_threads_match_names_read_from_one()
    {
        var fixture = new BindingFixture();
        for (int i = 0; i < 300; i++) fixture.Method(fixture.Player, "\u0e01" + (char)(0x4E00 + i), i % 2 == 0 ? fixture.Int : fixture.Float);
        var single = fixture.Build();
        var expected = single.Methods.Select(method => single.Names.Method(method.Index)).ToArray();

        for (int round = 0; round < 20; round++)
        {
            var program = fixture.Build();
            var actual = new string[program.Methods.Length];
            Parallel.For(0, actual.Length, i => actual[i] = program.Names.Method(i));
            Assert.Equal(expected, actual);
        }
    }
}
