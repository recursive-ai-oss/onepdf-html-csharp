namespace OnePdf.Html.Tests;

public class FileOutputTests
{
    private static byte[] Doc() => MiniPdf.Build([new MiniPage(["first page"]), new MiniPage(["second page"])], title: "Two");

    [Fact]
    public void SingleFileWithAssetFiles()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            string output = Path.Combine(dir, "doc.html");
            PdfHtmlResult r = PdfHtml.Convert(Doc(), output, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, Assets = PdfHtmlAssetMode.Files });
            Assert.Equal(2, r.PageCount);
            string html = File.ReadAllText(output);
            Assert.Contains("src=\"doc_files/page-0001-1.png\"", html, StringComparison.Ordinal);
            Assert.DoesNotContain("data:image", html, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(dir, "doc_files", "page-0001-1.png")));
            Assert.True(File.Exists(Path.Combine(dir, "doc_files", "page-0002-1.png")));
            byte[] png = File.ReadAllBytes(Path.Combine(dir, "doc_files", "page-0001-1.png"));
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void PagePerFileWritesIndexPagesAndAssets()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            string output = Path.Combine(dir, "pages");
            PdfHtml.Convert(Doc(), output, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, Layout = PdfHtmlOutputLayout.PagePerFile, Assets = PdfHtmlAssetMode.Files });
            Assert.True(File.Exists(Path.Combine(output, "index.html")));
            string p1 = File.ReadAllText(Path.Combine(output, "page-0001.html"));
            Assert.StartsWith("<!DOCTYPE html>", p1, StringComparison.Ordinal);
            Assert.Contains("src=\"assets/page-0001-1.png\"", p1, StringComparison.Ordinal);
            Assert.DoesNotContain("second", p1, StringComparison.Ordinal);
            Assert.Contains("second", File.ReadAllText(Path.Combine(output, "page-0002.html")), StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(output, "assets", "page-0002-1.png")));
            string index = File.ReadAllText(Path.Combine(output, "index.html"));
            Assert.Contains("href=\"page-0002.html\"", index, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void InlineAssetsNeedNoOtherFile()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            string output = Path.Combine(dir, "doc.html");
            PdfHtml.Convert(Doc(), output, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
            Assert.Contains("src=\"data:image/png;base64,", File.ReadAllText(output), StringComparison.Ordinal);
            Assert.Equal(["doc.html"], Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).ToArray());
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void LinksBetweenPagesUsePageFilesWhenPagesAreSeparate()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["go"], [new MiniLink(72, 730, 60, 20, "/Dest [{P1} /Fit]")]), new MiniPage(["there"])]);
        string dir = ConverterTests.NewTempDir();
        try
        {
            PdfHtml.Convert(pdf, Path.Combine(dir, "p"), new PdfHtmlOptions { Layout = PdfHtmlOutputLayout.PagePerFile });
            Assert.Contains("href=\"page-0002.html\"", File.ReadAllText(Path.Combine(dir, "p", "page-0001.html")), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
