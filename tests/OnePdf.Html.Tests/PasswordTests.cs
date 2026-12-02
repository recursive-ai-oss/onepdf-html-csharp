namespace OnePdf.Html.Tests;

public class PasswordTests
{
    private static string Encrypted => TestData.Of("generated", "enc-raw-aes-128.pdf");

    [Fact]
    public void WrongOrMissingPasswordIsATypedError()
    {
        Assert.Throws<PdfPasswordException>(() => PdfHtml.Convert(Encrypted));
        Assert.Throws<PdfPasswordException>(() => PdfHtml.Convert(Encrypted, new PdfHtmlOptions { Password = "definitely wrong" }));
    }

    [Fact]
    public void DocumentedPasswordConverts()
    {
        string? pw = CorpusTests.PasswordFor("generated/enc-raw-aes-128.pdf");
        Assert.False(string.IsNullOrEmpty(pw));
        string html = PdfHtml.Convert(Encrypted, new PdfHtmlOptions { Password = pw });
        Assert.Contains("id=\"page-1\"", html, StringComparison.Ordinal);
        string fixedHtml = PdfHtml.Convert(Encrypted, new PdfHtmlOptions { Password = pw, Mode = PdfHtmlMode.FixedLayout, PageRanges = PdfHtmlPageRanges.Parse("1") });
        Assert.Contains("<section", fixedHtml, StringComparison.Ordinal);
        Assert.Contains("data-page-no=\"1\"", fixedHtml, StringComparison.Ordinal);
    }
}
