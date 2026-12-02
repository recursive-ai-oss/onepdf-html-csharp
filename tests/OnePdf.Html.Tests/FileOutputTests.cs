namespace OnePdf.Html.Tests;

public class FileOutputTests
{
    private static byte[] Doc() => RawPdf.PagesWithPicture("first page", "second page");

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
            Assert.Matches("href=\"doc_files/img-[A-Za-z0-9_-]{12}\\.png\"", html);
            Assert.DoesNotContain("data:image", html, StringComparison.Ordinal);
            // Both pages show the same picture: one file, defined once and used twice.
            string[] files = Directory.GetFiles(Path.Combine(dir, "doc_files"), "*.png");
            Assert.Single(files);
            Assert.Equal(1, html.Split("<image id=", StringSplitOptions.None).Length - 1);
            Assert.Equal(2, html.Split("<use href=", StringSplitOptions.None).Length - 1);
            byte[] png = File.ReadAllBytes(files[0]);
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
            Assert.Matches("href=\"assets/img-[A-Za-z0-9_-]{12}\\.png\"", p1);
            Assert.DoesNotContain("second", p1, StringComparison.Ordinal);
            Assert.Contains("second", File.ReadAllText(Path.Combine(output, "page-0002.html")), StringComparison.Ordinal);
            Assert.Single(Directory.GetFiles(Path.Combine(output, "assets"), "*.png"));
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
            string html = File.ReadAllText(output);
            Assert.Contains("href=\"data:image/png;base64,", html, StringComparison.Ordinal);
            // The picture both pages show is written once.
            Assert.Equal(1, html.Split("data:image/png", StringSplitOptions.None).Length - 1);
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
