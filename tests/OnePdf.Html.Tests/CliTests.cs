namespace OnePdf.Html.Tests;

public class CliTests
{
    private static (int Code, string Out, string Err, byte[] Stdout) Run(params string[] args)
    {
        var @out = new StringWriter();
        var err = new StringWriter();
        using var stdout = new MemoryStream();
        int code = Tool.Cli.Run(args, new MemoryStream(), stdout, @out, err, CancellationToken.None);
        return (code, @out.ToString(), err.ToString(), stdout.ToArray());
    }

    [Fact]
    public void ConvertsAPdfBesideTheInputInBothModes()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            string pdf = Path.Combine(dir, "a.pdf");
            File.WriteAllBytes(pdf, RawPdf.PagesWithPicture("cli text"));
            Assert.Equal(0, Run(pdf, "-q").Code);
            Assert.Contains("cli text", File.ReadAllText(Path.Combine(dir, "a.html")), StringComparison.Ordinal);
            Assert.Equal(0, Run(pdf, "--mode", "fixed", "-o", Path.Combine(dir, "f.html"), "-q").Code);
            Assert.Contains("data:image/png", File.ReadAllText(Path.Combine(dir, "f.html")), StringComparison.Ordinal);
            Assert.Equal(0, Run("to-html", pdf, "--per-page", "--assets", "files", "-m", "fixed", "-q").Code);
            Assert.True(File.Exists(Path.Combine(dir, "a_pages", "index.html")));
            Assert.Single(Directory.GetFiles(Path.Combine(dir, "a_pages", "assets"), "img-*.png"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void WritesToStandardOutput()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            string pdf = Path.Combine(dir, "a.pdf");
            File.WriteAllBytes(pdf, MiniPdf.Build([new MiniPage(["to stdout"])]));
            var r = Run(pdf, "-o", "-", "-q");
            Assert.Equal(0, r.Code);
            Assert.Contains("to stdout", System.Text.Encoding.UTF8.GetString(r.Stdout), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ExitCodes()
    {
        Assert.Equal(2, Run().Code);
        Assert.Equal(0, Run("--help").Code);
        Assert.Contains("to-pdf", Run("--help").Out, StringComparison.Ordinal);
        Assert.Equal(2, Run("x.pdf", "--mode", "nonsense").Code);
        Assert.Equal(2, Run("x.pdf", "--pages", "0").Code);
        Assert.Equal(2, Run("x.pdf", "--nope").Code);
        Assert.Equal(1, Run(Path.Combine(TestData.Root, "missing.pdf"), "-q").Code);
        string enc = TestData.Of("generated", "enc-raw-aes-128.pdf");
        Assert.Equal(3, Run(enc, "-o", "-", "-q").Code);
        // HTML input goes to the other direction (covered by the HTML to PDF tests); a missing file fails there.
        var r = Run(Path.Combine(TestData.Root, "missing.html"), "-o", "-", "-q");
        Assert.Equal(1, r.Code);
        Assert.Contains("could not be read", r.Err, StringComparison.Ordinal);
    }
}
