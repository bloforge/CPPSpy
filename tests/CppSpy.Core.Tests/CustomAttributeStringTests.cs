using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CustomAttributeStringTests
{
    [Fact]
    public void QuoteStringEscapesLineBreaksAndSeparators()
    {
        Assert.Equal("\"Length = {\\n}\\r\\u2028\\u2029\\u0085\"", CustomAttributeAnalyzer.QuoteString("Length = {\n}\r\u2028\u2029\u0085"));
    }

    [Fact]
    public void QuoteStringEscapesQuotesAndBackslashes()
    {
        Assert.Equal("\"say \\\"hi\\\" c:\\\\x\\tend\"", CustomAttributeAnalyzer.QuoteString("say \"hi\" c:\\x\tend"));
    }
}
