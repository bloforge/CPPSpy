using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class SyntaxNestingTests
{
    private const int Deep = 20000;

    private static IReadOnlyList<Diagnostic> ParseOnSmallStack(string text)
    {
        IReadOnlyList<Diagnostic> diagnostics = [];
        var thread = new Thread(() => diagnostics = SyntaxTree.Parse(text).Diagnostics, 1 << 20);
        thread.Start();
        thread.Join();
        return diagnostics;
    }

    private static string InMethod(string body) => "class C { void M() { " + body + " } }";

    private static void AssertTooDeep(string text) =>
        Assert.Contains(ParseOnSmallStack(text), diagnostic => diagnostic.Code == DiagnosticCodes.NestedTooDeeply);

    [Fact]
    public void OrdinaryNestingIsNotTooDeep()
    {
        string text = InMethod("var x = " + new string('(', 50) + "1" + new string(')', 50) + ";");
        Assert.DoesNotContain(ParseOnSmallStack(text), diagnostic => diagnostic.Code == DiagnosticCodes.NestedTooDeeply);
    }

    [Fact]
    public void DeepParenthesesReportAnErrorInsteadOfCrashing() =>
        AssertTooDeep(InMethod("var x = " + new string('(', Deep) + "1" + new string(')', Deep) + ";"));

    [Fact]
    public void DeepPrefixOperatorsReportAnErrorInsteadOfCrashing() =>
        AssertTooDeep(InMethod("var x = " + new string('!', Deep) + "true;"));

    [Fact]
    public void DeepAssignmentChainsReportAnErrorInsteadOfCrashing() =>
        AssertTooDeep(InMethod(string.Concat(Enumerable.Repeat("a = ", Deep)) + "1;"));

    [Fact]
    public void DeepInitializersReportAnErrorInsteadOfCrashing() =>
        AssertTooDeep(InMethod("int[] a = " + new string('{', Deep) + new string('}', Deep) + ";"));

    [Fact]
    public void DeepBlocksReportAnErrorInsteadOfCrashing() =>
        AssertTooDeep(InMethod(new string('{', Deep) + new string('}', Deep)));

    [Fact]
    public void DeepGenericTypesReportAnErrorInsteadOfCrashing() =>
        AssertTooDeep("class C { " + string.Concat(Enumerable.Repeat("List<", Deep)) + "int" + new string('>', Deep) + " x; }");

    [Fact]
    public void DeepNestedClassesReportAnErrorInsteadOfCrashing() =>
        AssertTooDeep(string.Concat(Enumerable.Repeat("class C { ", Deep)) + new string('}', Deep));
}
