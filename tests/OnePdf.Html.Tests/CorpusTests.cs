using System.Text.Json;

namespace OnePdf.Html.Tests;

/// <summary>Every committed test PDF converts in both modes: no exception except the typed errors a file can legitimately give.</summary>
public class CorpusTests
{
    private static readonly string[] Folders = ["realworld", "pdf20examples", "repros", "generated", "govdocs"];

    public static IEnumerable<TheoryDataRow<string>> Files() =>
        Folders.SelectMany(f => Directory.EnumerateFiles(TestData.Of(f), "*.pdf").Order(StringComparer.Ordinal))
            .Select(p => new TheoryDataRow<string>(Path.GetRelativePath(TestData.Root, p).Replace('\\', '/')) { TestDisplayName = Path.GetRelativePath(TestData.Root, p) });

    /// <summary>The password a test file is documented to open with, from its truth sidecar or the repro notes.</summary>
    internal static string? PasswordFor(string relativePath)
    {
        string name = Path.GetFileNameWithoutExtension(relativePath);
        if (relativePath.EndsWith("repros/encrypted-objstm-aes128.pdf", StringComparison.Ordinal))
        {
            return "up";
        }

        string truth = TestData.Of("generated", "truth", name + ".json");
        if (!File.Exists(truth))
        {
            return null;
        }

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(truth));
        if (doc.RootElement.TryGetProperty("passwords", out JsonElement pw) && pw.TryGetProperty("user", out JsonElement user))
        {
            string? u = user.GetString();
            return string.IsNullOrEmpty(u) ? (pw.TryGetProperty("owner", out JsonElement o) ? o.GetString() : null) : u;
        }

        return null;
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void ConvertsInBothModes(string relative)
    {
        string path = TestData.Of(relative.Split('/'));
        string? password = PasswordFor(relative);
        foreach (PdfHtmlMode mode in new[] { PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout })
        {
            var options = new PdfHtmlOptions
            {
                Mode = mode,
                Password = password,
                // The page picture is the slow part: the fixed mode is exercised on the first pages of long files.
                PageRanges = mode == PdfHtmlMode.FixedLayout ? PdfHtmlPageRanges.Parse("1-3") : PdfHtmlPageRanges.All,
                MaxDegreeOfParallelism = 1,
            };
            string html;
            try
            {
                html = PdfHtml.Convert(path, options);
            }
            catch (PdfFormatException)
            {
                // A file that cannot be read even after repair is refused with a typed error, in both modes.
                Assert.Contains(relative, Unreadable);
                return;
            }

            Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
            Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("<link", html, StringComparison.OrdinalIgnoreCase);
            AssertNoRemoteReferences(html);
        }
    }

    /// <summary>Files the library cannot open at all: broken beyond repair on purpose.</summary>
    private static readonly string[] Unreadable = [];

    internal static void AssertNoRemoteReferences(string html)
    {
        // Links the PDF itself carries may be http(s); nothing that loads (src, srcset, url(), link, import) may be remote.
        Assert.DoesNotMatch(@"\bsrc\s*=\s*[""']?\s*(https?:)?//", html);
        Assert.DoesNotMatch(@"url\(\s*[""']?\s*(https?:)?//", html);
        Assert.DoesNotContain("@import", html, StringComparison.Ordinal);
    }
}
