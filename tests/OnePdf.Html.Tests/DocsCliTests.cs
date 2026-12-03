using System.Runtime.CompilerServices;

namespace OnePdf.Html.Tests;

public class DocsCliTests
{
    private static string CliDoc([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "docs", "cli.md"));

    /// <summary>The command-line reference quotes the tool's own help text, so it cannot say something the tool does not.</summary>
    [Fact]
    public void TheCommandLineReferenceQuotesTheHelpText()
    {
        var @out = new StringWriter();
        int code = Tool.Cli.Run(["--help"], new MemoryStream(), new MemoryStream(), @out, new StringWriter(), CancellationToken.None);
        Assert.Equal(0, code);

        string doc = File.ReadAllText(CliDoc()).Replace("\r\n", "\n", StringComparison.Ordinal);
        const string Begin = "<!-- help:begin -->\n```text\n";
        const string End = "\n```\n<!-- help:end -->";
        int start = doc.IndexOf(Begin, StringComparison.Ordinal);
        int stop = doc.IndexOf(End, StringComparison.Ordinal);
        Assert.True(start >= 0 && stop > start, "docs/cli.md lost its help block");
        string quoted = doc[(start + Begin.Length)..stop];
        Assert.Equal(@out.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n'), quoted);
    }
}
