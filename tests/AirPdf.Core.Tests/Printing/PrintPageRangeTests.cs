using AirPdf.Core.Printing;
using Xunit;

namespace AirPdf.Core.Tests.Printing;

public sealed class PrintPageRangeTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyInputMeansEveryPage(string? text)
    {
        var range = PrintPageRange.Parse(text, 8);

        Assert.Equal(8, range.Count);
        Assert.Equal(Enumerable.Range(1, 8), range.Pages);
    }

    [Fact]
    public void ParsesRunsSinglesAndOpenEnds()
    {
        var range = PrintPageRange.Parse("1-3,7,9-", 10);

        Assert.Equal([1, 2, 3, 7, 9, 10], range.Pages);
        Assert.Equal("1-3,7,9-10", range.ToString());
    }

    [Fact]
    public void CollapsesDuplicatesAndOrdersPages()
    {
        var range = PrintPageRange.Parse("7,1-3,3,2", 10);

        Assert.Equal([1, 2, 3, 7], range.Pages);
        Assert.Equal("1-3,7", range.ToString());
    }

    [Fact]
    public void AcceptsTheDashesKeyboardsActuallyProduce()
    {
        var range = PrintPageRange.Parse("1\u20133, 5\u20146", 10);

        Assert.Equal([1, 2, 3, 5, 6], range.Pages);
    }

    [Fact]
    public void RejectsAPageOutsideTheDocument()
    {
        var ok = PrintPageRange.TryParse("1-9", 8, out _, out var error);

        Assert.False(ok);
        Assert.Equal("Page 9 is outside this document (1-8).", error);
    }

    [Theory]
    [InlineData("5-2", "Page range \"5-2\" runs backwards.")]
    [InlineData("abc", "\"abc\" is not a page number.")]
    [InlineData("0", "Page 0 is outside this document (1-8).")]
    [InlineData("-0", "Page 0 is outside this document (1-8).")]
    public void RejectsMalformedRanges(string text, string expected)
    {
        var ok = PrintPageRange.TryParse(text, 8, out _, out var error);

        Assert.False(ok);
        Assert.Equal(expected, error);
    }

    [Fact]
    public void RejectsADocumentWithoutPages()
    {
        var ok = PrintPageRange.TryParse("1", 0, out _, out var error);

        Assert.False(ok);
        Assert.Equal("The document has no pages to print.", error);
    }

    [Fact]
    public void SinglePageRoundTrips()
    {
        var range = PrintPageRange.Single(4);

        Assert.Equal([4], range.Pages);
        Assert.Equal("4", range.ToString());
    }
}
