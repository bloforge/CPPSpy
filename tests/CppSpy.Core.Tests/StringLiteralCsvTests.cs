using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class StringLiteralCsvTests
{
    [Fact]
    public void PlainTextIsNotQuoted() => Assert.Equal("hello", StringLiteralCsv.Field("hello"));

    [Fact]
    public void EmptyFieldStaysEmpty() => Assert.Equal("", StringLiteralCsv.Field(""));

    [Fact]
    public void CommaQuotesTheField() => Assert.Equal("\"a,b\"", StringLiteralCsv.Field("a,b"));

    [Fact]
    public void QuoteIsDoubledAndQuotesTheField() => Assert.Equal("\"say \"\"hi\"\"\"", StringLiteralCsv.Field("say \"hi\""));

    [Fact]
    public void LineBreaksQuoteTheField() => Assert.Equal("\"a\nb\"", StringLiteralCsv.Field("a\nb"));

    [Fact]
    public void CarriageReturnQuotesTheField() => Assert.Equal("\"a\rb\"", StringLiteralCsv.Field("a\rb"));

    [Fact]
    public void RowJoinsFieldsWithCommas() => Assert.Equal("1,\"x,y\",,2", StringLiteralCsv.Row("1", "x,y", "", "2"));
}
