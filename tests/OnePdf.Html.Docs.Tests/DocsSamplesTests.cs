using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace OnePdf.Html.Docs.Tests;

/// <summary>
/// Keeps the README and the guides honest: every C# block in them is in <c>Samples.cs</c>, which is compiled, and the blocks that are safe to
/// run are run against small input files. Every relative link in the documentation leads to a file and heading that exist.
/// </summary>
public sealed partial class DocsSamplesTests
{
    private static readonly string[] DocFiles =
    [
        "README.md",
        "docs/pdf-to-html.md",
        "docs/html-to-pdf.md",
        "docs/cli.md",
        "docs/diagnostics.md",
    ];

    private static readonly string[] AllMarkdown =
    [
        .. DocFiles,
        "docs/architecture.md",
        "CHANGELOG.md",
        "THIRD-PARTY-NOTICES.md",
        "src/OnePdf.Html/PACKAGE.md",
        "src/OnePdf.Html.Ocr/PACKAGE.md",
        "src/OnePdf.Html.Render/PACKAGE.md",
        "src/OnePdf.Html.Tool/PACKAGE.md",
    ];

    private static string RepoRoot { get; } = Locate();

    private static string Locate([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string SamplesSource { get; } = File.ReadAllText(Path.Combine(RepoRoot, "tests", "OnePdf.Html.Docs.Tests", "Samples.cs"));

    private static string Squash(string text) => WhiteSpace().Replace(text, string.Empty);

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhiteSpace();

    [GeneratedRegex(@"```csharp\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex CSharpBlock();

    [GeneratedRegex(@"^using [A-Za-z.]+;\s*$", RegexOptions.Multiline)]
    private static partial Regex UsingDirective();

    [Fact]
    public void EveryCSharpBlockIsInTheCompiledSamples()
    {
        string source = Squash(SamplesSource);
        int blocks = 0;
        foreach (string doc in DocFiles)
        {
            string text = File.ReadAllText(Path.Combine(RepoRoot, doc));
            foreach (Match m in CSharpBlock().Matches(text))
            {
                blocks++;
                string block = m.Groups[1].Value;
                foreach (Match u in UsingDirective().Matches(block))
                {
                    Assert.True(SamplesSource.Contains(u.Value.Trim(), StringComparison.Ordinal), $"{doc}: '{u.Value.Trim()}' is not in Samples.cs");
                }

                string code = Squash(UsingDirective().Replace(block, string.Empty));
                Assert.True(source.Contains(code, StringComparison.Ordinal), $"{doc}: a C# block is not in Samples.cs (regenerate it from the docs):\n{block}");
            }
        }

        Assert.True(blocks >= 20, $"expected the docs to hold samples, found {blocks}");
    }

    [Fact]
    public void SamplesRun()
    {
        string dir = Path.Combine(Path.GetTempPath(), "onepdf-html-docs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string previous = Directory.GetCurrentDirectory();
        try
        {
            string data = Path.Combine(RepoRoot, "testdata", "generated");
            File.Copy(Path.Combine(data, "lo-report-tagged.pdf"), Path.Combine(dir, "report.pdf"));
            File.Copy(Path.Combine(data, "lo-report-tagged.pdf"), Path.Combine(dir, "scan.pdf"));
            File.Copy(Path.Combine(data, "enc-raw-aes-128.pdf"), Path.Combine(dir, "locked.pdf"));
            File.WriteAllText(
                Path.Combine(dir, "page.html"),
                "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Report</title></head>" +
                "<body><h1>Quarterly report</h1><p>Sales rose. See <a href=\"https://example.org/\">the site</a>.</p>" +
                "<table><tr><th>Month</th><th>Units</th></tr><tr><td>April</td><td>31</td></tr></table></body></html>");
            Directory.SetCurrentDirectory(dir);

            MethodInfo[] methods = [.. typeof(Samples).GetMethods(BindingFlags.Public | BindingFlags.Static).OrderBy(static m => m.Name, StringComparer.Ordinal)];
            Assert.True(methods.Length >= 20);
            var failures = new StringBuilder();
            foreach (MethodInfo method in methods)
            {
                try
                {
                    method.Invoke(null, null);
                }
                catch (TargetInvocationException e)
                {
                    failures.AppendLine($"{method.Name}: {e.InnerException}");
                }
            }

            Assert.True(failures.Length == 0, failures.ToString());
            Assert.True(File.Exists(Path.Combine(dir, "fixed.html")));
            Assert.True(File.Exists(Path.Combine(dir, "pages", "index.html")));
            Assert.True(File.Exists(Path.Combine(dir, "letter.pdf")));
            Assert.StartsWith("%PDF", File.ReadAllText(Path.Combine(dir, "archive.pdf"), Encoding.Latin1), StringComparison.Ordinal);
        }
        finally
        {
            Directory.SetCurrentDirectory(previous);
            Directory.Delete(dir, true);
        }
    }

    [GeneratedRegex(@"(?<![!\w])\[[^\]\n]*\]\(([^)\s]+)\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"^#{1,6}\s+(.*?)\s*#*\s*$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    // The anchor GitHub makes from a heading: lower case, spaces to hyphens, anything but letters, digits, hyphens and underscores removed.
    private static string Slug(string heading)
    {
        string text = heading.Replace("`", string.Empty, StringComparison.Ordinal).Trim().ToLowerInvariant();
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
            {
                sb.Append(c);
            }
            else if (c == ' ')
            {
                sb.Append('-');
            }
        }

        return sb.ToString();
    }

    [Fact]
    public void RelativeLinksResolve()
    {
        int checkedLinks = 0;
        foreach (string doc in AllMarkdown)
        {
            string path = Path.Combine(RepoRoot, doc);
            string text = File.ReadAllText(path);
            // Fenced blocks hold commands and samples, not links.
            text = Regex.Replace(text, "```.*?```", string.Empty, RegexOptions.Singleline);
            foreach (Match m in MarkdownLink().Matches(text))
            {
                string target = m.Groups[1].Value;
                if (target.Contains("://", StringComparison.Ordinal) || target.StartsWith("mailto:", StringComparison.Ordinal))
                {
                    continue;
                }

                checkedLinks++;
                int hash = target.IndexOf('#', StringComparison.Ordinal);
                string file = hash >= 0 ? target[..hash] : target;
                string anchor = hash >= 0 ? target[(hash + 1)..] : string.Empty;
                string full = file.Length == 0 ? path : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, file));
                Assert.True(File.Exists(full), $"{doc}: link '{target}' leads to no file");
                if (anchor.Length > 0 && full.EndsWith(".md", StringComparison.Ordinal))
                {
                    string targetText = Regex.Replace(File.ReadAllText(full), "```.*?```", string.Empty, RegexOptions.Singleline);
                    bool found = Heading().Matches(targetText).Any(h => Slug(h.Groups[1].Value) == anchor);
                    Assert.True(found, $"{doc}: link '{target}' leads to no heading");
                }
            }
        }

        Assert.True(checkedLinks > 20);
    }
}
