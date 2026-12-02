using OnePdf;

namespace OnePdf.Html.Render.Tests;

public class CliTests
{
    private static (int Code, string Out, string Err, byte[] Stdout) Run(byte[]? stdin, params string[] args)
    {
        var @out = new StringWriter();
        var err = new StringWriter();
        using var stdout = new MemoryStream();
        int code = Tool.Cli.Run(args, new MemoryStream(stdin ?? []), stdout, @out, err, CancellationToken.None);
        return (code, @out.ToString(), err.ToString(), stdout.ToArray());
    }

    private static (int Code, string Out, string Err, byte[] Stdout) Run(params string[] args) => Run(null, args);

    [Fact]
    public void ConvertsAFileBesideTheInput()
    {
        string dir = Support.NewDir();
        try
        {
            string html = Path.Combine(dir, "a.html");
            File.WriteAllText(html, Support.Sections(2));
            Assert.Equal(0, Run(html, "-q").Code);
            using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(Path.Combine(dir, "a.pdf")));
            Assert.Equal(2, doc.Pages.Count);

            // Option values are not mistaken for the input; the options reach the converter.
            string target = Path.Combine(dir, "b.pdf");
            Assert.Equal(0, Run("--page-size", "Letter", "--landscape", "--margin", "10mm", "--page-numbers", "--links", "none", "-o", target, html, "-q").Code);
            using PdfDocument b = PdfDocument.Open(File.ReadAllBytes(target));
            PdfRectangle box = b.Pages[0].MediaBox;
            Assert.Equal(792, Math.Round(box.Right - box.Left));
            Assert.Contains("Page 2 of 2", Support.Flat(b.Pages[1].ExtractText().Text), StringComparison.Ordinal);
            Assert.Equal(0, Run("to-pdf", html, "-o", Path.Combine(dir, "c.pdf"), "--profile", "ua1", "-q").Code);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ConvertsStandardInputToStandardOutput()
    {
        byte[] html = System.Text.Encoding.UTF8.GetBytes(Support.Sections(1));
        var r = Run(html, "-", "-o", "-", "-q");
        Assert.Equal(0, r.Code);
        Assert.Contains("Body text of section 1", Support.Text(r.Stdout), StringComparison.Ordinal);
        Assert.Equal(2, Run(html, "-", "-q").Code);
    }

    [Fact]
    public void ConvertsAUrlFromALocalServer()
    {
        string dir = Support.NewDir();
        using var server = new TestServer();
        server.Add("/page.html", "text/html; charset=utf-8", Support.Sections(1));
        try
        {
            string target = Path.Combine(dir, "u.pdf");
            var r = Run(server.Base + "/page.html", "-o", target, "-q");
            Assert.Equal(0, r.Code);
            Assert.Equal(1, server.Count("/page.html"));
            Assert.Contains("Section 1", Support.Text(File.ReadAllBytes(target)), StringComparison.Ordinal);
            Assert.Equal(1, Run(server.Base + "/missing.html", "-o", target, "-q").Code);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SeveralFilesGoToADirectory()
    {
        string dir = Support.NewDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.html"), Support.Sections(1));
            File.WriteAllText(Path.Combine(dir, "b.html"), Support.Sections(2));
            Assert.Equal(2, Run(Path.Combine(dir, "a.html"), Path.Combine(dir, "b.html"), "-q").Code);
            Assert.Equal(0, Run(Path.Combine(dir, "a.html"), Path.Combine(dir, "b.html"), "-o", Path.Combine(dir, "out"), "-q").Code);
            Assert.True(File.Exists(Path.Combine(dir, "out", "a.pdf")));
            Assert.True(File.Exists(Path.Combine(dir, "out", "b.pdf")));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void UsageErrorsAndResourceOptions()
    {
        Assert.Equal(2, Run("to-pdf", "x.html", "--page-size", "huge").Code);
        Assert.Equal(2, Run("to-pdf", "x.html", "--margin", "5furlongs").Code);
        Assert.Equal(2, Run("to-pdf", "x.html", "--profile", "nope").Code);
        Assert.Equal(2, Run("to-pdf", "x.html", "--bogus").Code);
        Assert.Equal(1, Run("to-pdf", "does-not-exist.html", "-o", Path.Combine(Support.NewDir(), "x.pdf")).Code);
        Assert.Contains("to-pdf", Run("--help").Out, StringComparison.Ordinal);
        Assert.Contains("--page-size", Run("--help").Out, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("A4", 210, 297)]
    [InlineData("210x297mm", 210, 297)]
    [InlineData("8.5x11in", 215.9, 279.4)]
    [InlineData("100mmx50mm", 100, 50)]
    public void PageSizesParse(string text, double wMm, double hMm)
    {
        string dir = Support.NewDir();
        try
        {
            string html = Path.Combine(dir, "a.html");
            File.WriteAllText(html, "<html lang=\"en\"><head><title>T</title></head><body>x</body></html>");
            Assert.Equal(0, Run(html, "--page-size", text, "-q").Code);
            using PdfDocument doc = PdfDocument.Open(File.ReadAllBytes(Path.Combine(dir, "a.pdf")));
            PdfRectangle box = doc.Pages[0].MediaBox;
            Assert.Equal(wMm, (box.Right - box.Left) / 72 * 25.4, 0);
            Assert.Equal(hMm, (box.Top - box.Bottom) / 72 * 25.4, 0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
