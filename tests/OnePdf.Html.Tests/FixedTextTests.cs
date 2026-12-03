using System.Globalization;
using System.Text.RegularExpressions;

namespace OnePdf.Html.Tests;

public partial class FixedTextTests
{
    private static string Fixed(string file, int? page = null, bool repro = false)
    {
        var options = new PdfHtmlOptions
        {
            Mode = PdfHtmlMode.FixedLayout,
            MaxDegreeOfParallelism = 1,
            PageRanges = PdfHtmlPageRanges.Parse(page is null ? "1-" : page.Value.ToString(CultureInfo.InvariantCulture)),
        };
        return PdfHtml.Convert(TestData.Of(repro ? "repros" : "generated", file), options);
    }

    /// <summary>What a reader copies: the text of the page's lines in document order, without the text a reader neither selects nor hears (private-use glyphs).</summary>
    private static string CopiedText(string html)
    {
        int i = html.IndexOf("<section", StringComparison.Ordinal);
        Assert.True(i >= 0, "no page");
        string layer = StyleElement().Replace(html[i..], string.Empty);
        layer = SvgElement().Replace(layer, string.Empty);
        layer = HiddenSpan().Replace(layer, string.Empty);
        // One line per positioned block.
        layer = layer.Replace("</div>", "\n", StringComparison.Ordinal);
        return System.Net.WebUtility.HtmlDecode(Tags().Replace(layer, string.Empty));
    }

    [GeneratedRegex("<svg.*?</svg>", RegexOptions.Singleline)]
    private static partial Regex SvgElement();

    [GeneratedRegex("<span[^>]*aria-hidden=\"true\"[^>]*>.*?</span>", RegexOptions.Singleline)]
    private static partial Regex HiddenSpan();

    [GeneratedRegex("<style>.*?</style>", RegexOptions.Singleline)]
    private static partial Regex StyleElement();

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"transform:matrix\(([-\d.]+),([-\d.]+),([-\d.]+),([-\d.]+),([-\d.]+),([-\d.]+)\)")]
    private static partial Regex Matrix();

    [Fact]
    public void LigaturesAreDrawnAsTheirGlyphAndCopyAsTheirLetters()
    {
        string html = Fixed("chrome-ligatures.pdf");
        string copied = CopiedText(html);
        Assert.Contains("The office staff offered affluent fluffy waffles", copied, StringComparison.Ordinal);
        Assert.Contains("efficient workflows suffice.", copied, StringComparison.Ordinal);
        foreach (char c in "\uFB00\uFB01\uFB02\uFB03\uFB04")
        {
            Assert.DoesNotContain(c, copied);
        }

        // The page's text is the text of the page: one layer, set in a font of the page's own glyphs.
        Assert.Contains("@font-face{font-family:p1f0", html, StringComparison.Ordinal);
        Assert.DoesNotContain("data-g=", html, StringComparison.Ordinal);
    }

    [Fact]
    public void RotatedTextIsTurnedInPlaceAndStillReadsAsOneLine()
    {
        string html = Fixed("chrome-rotated-text.pdf");
        string copied = CopiedText(html);
        Assert.Contains("By nine the market stalls were open, and the smell of fresh bread drifted along the quay toward the old customs house.", copied.Replace("\n", " ", StringComparison.Ordinal).Replace("  ", " ", StringComparison.Ordinal), StringComparison.Ordinal);
        bool turned = false;
        foreach (Match m in Matrix().Matches(html))
        {
            turned |= Math.Abs(double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)) > 0.1;
        }

        Assert.True(turned, "no text block carries a rotation");
    }

    [Fact]
    public void VerticalTextIsOneLinePlacedGlyphByGlyph()
    {
        string html = Fixed("lo-vertical-ja.pdf");
        string copied = CopiedText(html);
        Assert.Contains("すべての人間は、生れながらにして自由であり", copied, StringComparison.Ordinal);
        Assert.Contains("position:relative;top:", html, StringComparison.Ordinal);
    }

    [Fact]
    public void RightToLeftTextIsCopiedInLogicalOrder()
    {
        string copied = CopiedText(Fixed("chrome-rtl-arabic.pdf"));
        Assert.Contains("يولد جميع الناس أحرارا متساوين في الكرامة والحقوق", copied, StringComparison.Ordinal);
    }

    [Fact]
    public void InvisibleTextLayerIsSelectableAndNotDrawn()
    {
        string html = Fixed("skew-ocr-layer.pdf", repro: true);
        string copied = CopiedText(html);
        Assert.True(copied.Trim().Length > 20, "the invisible layer is not selectable");
        // The text is invisible in the file: no font of glyph shapes is written for it, only one that carries advances.
        Assert.DoesNotContain("@font-face{font-family:p1f", html, StringComparison.Ordinal);
        Assert.Contains("@font-face{font-family:p1g", html, StringComparison.Ordinal);
        Assert.Contains("color:transparent", html, StringComparison.Ordinal);
    }

    [Fact]
    public void NonEmbeddedHelveticaBecomesAWebFont()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["Hello, fixed layout"])]);
        string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
        Assert.Contains("Hello, fixed layout", CopiedText(html), StringComparison.Ordinal);
        Assert.Contains("@font-face{font-family:p1f0", html, StringComparison.Ordinal);
        Assert.Contains("data:font/woff2;base64,", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Type3TextIsSelectableAndHasNoFontOfShapes()
    {
        string html = Fixed("raw-type3.pdf");
        // A Type 3 glyph is a drawing: the composer draws it, the text over it is transparent and carries the Unicode.
        Assert.DoesNotContain("@font-face{font-family:p1f", html, StringComparison.Ordinal);
        Assert.Contains("color:transparent", html, StringComparison.Ordinal);
        Assert.True(CopiedText(html).Trim().Length > 0, "the Type 3 text is not selectable");
    }

    [Fact]
    public void NumbersInRightToLeftTextKeepTheirOrderInAUnit()
    {
        string html = Fixed("chrome-bidi-mixed.pdf");
        // Words that run the other way from their line are spans that set their own direction, so their glyphs stay in order and the copied text is logical.
        Assert.Contains("<span class=\"u r\"", html, StringComparison.Ordinal);
        Assert.Contains("<span class=\"u\"", Fixed("rtl-bidi-logical-stream.pdf", repro: true), StringComparison.Ordinal);
    }

    [Fact]
    public void GlyphsOfOneCharacterWithDifferentShapesGetFontsOfTheirOwn()
    {
        string html = Fixed("chrome-rtl-arabic.pdf");
        // Arabic letters take several shapes for one character; each shape needs its own font because a character leads to one glyph.
        Assert.Contains("@font-face{font-family:p1f2", html, StringComparison.Ordinal);
    }

    [Fact]
    public void FixedTextIsTheSameSerialAndParallel()
    {
        foreach (string file in new[] { "chrome-ligatures.pdf", "chrome-bidi-mixed.pdf", "lo-vertical-ja.pdf" })
        {
            string Convert(int degree) => PdfHtml.Convert(TestData.Of("generated", file), new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxDegreeOfParallelism = degree });
            Assert.Equal(Convert(1), Convert(4));
        }
    }

    [Fact]
    public void CssFamiliesOptionWritesNoFonts()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["Hello, fixed layout"])]);
        string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, Fonts = PdfHtmlFontMode.CssFamilies });
        Assert.DoesNotContain("@font-face", html, StringComparison.Ordinal);
        Assert.Contains("font-family:Helvetica,Arial,sans-serif", html, StringComparison.Ordinal);
        Assert.Contains("Hello, fixed layout", CopiedText(html), StringComparison.Ordinal);
    }

    [Fact]
    public void RecognisedTextReplacesTheFilesOwnGlyphsAsSelectableText()
    {
        byte[] pdf = MiniPdf.Build([new MiniPage(["original text"])]);
        string html = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, TextSource = new Recognised("recognised words") });
        string copied = CopiedText(html);
        // The page still shows its own glyphs, but they are mapped privately: neither selected nor read, so the text exists once.
        Assert.Contains("recognised words", copied, StringComparison.Ordinal);
        Assert.DoesNotContain("original", copied, StringComparison.Ordinal);
        Assert.Contains("@font-face{font-family:p1f0", html, StringComparison.Ordinal);
        Assert.Contains("user-select:none", html, StringComparison.Ordinal);
    }

    private sealed class Recognised(string text) : IPdfHtmlTextSource
    {
        public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            var rect = new PdfRectangle(72, 700, 300, 720);
            var words = text.Split(' ').Select((w, i) => new PdfHtmlTextWord(w, new PdfRectangle(72 + (i * 80), 700, 140 + (i * 80), 720), 14)).ToArray();
            return new PdfHtmlPageText(PdfHtmlTextOrigin.Recognized, [new PdfHtmlTextBlock([new PdfHtmlTextLine(words, rect)], rect)]);
        }
    }

    [Fact]
    public void EveryWebFontWeWriteLoads()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            foreach (string file in new[] { "chrome-ligatures.pdf", "chrome-rtl-arabic.pdf", "lo-vertical-ja.pdf", "chrome-bidi-mixed.pdf" })
            {
                string output = Path.Combine(dir, Path.GetFileNameWithoutExtension(file) + ".html");
                PdfHtml.Convert(TestData.Of("generated", file), output, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, Assets = PdfHtmlAssetMode.Files });
            }

            int count = 0;
            foreach (string path in Directory.EnumerateFiles(dir, "*.woff2", SearchOption.AllDirectories))
            {
                byte[] woff2 = File.ReadAllBytes(path);
                // The container is checked here (signature, declared length, table count); browsers accepting every font is the browser run's check.
                Assert.Equal(0x774F4632u, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(woff2));
                Assert.Equal((uint)woff2.Length, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(woff2.AsSpan(8)));
                Assert.True(System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(woff2.AsSpan(12)) >= 8, path);
                count++;
            }

            Assert.True(count >= 4, "expected a font for each PDF font");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SpansFollowLetterSpacingAndGaps()
    {
        // Positions 0, 10, 20 with 5 px advances: a constant gap of 5 becomes letter spacing, a later jump becomes a margin.
        var entries = new List<PackEntry>();
        double[] pos = [0, 10, 20, 30, 100];
        foreach (double p in pos)
        {
            entries.Add(new PackEntry { Pos = p, HasPos = true, Adv = 5, Size = 10, Key = 0, Text = "a" });
        }

        List<PackedSpan> spans = SpanPacker.Pack(entries);
        Assert.Equal(2, spans.Count);
        Assert.Equal("aaaa", spans[0].Text.ToString());
        Assert.Equal(5, spans[0].Letter, 6);
        Assert.Equal(100 - 40, spans[1].Margin, 6);
    }

    [Fact]
    public void FrameMapsLocalPixelsToThePage()
    {
        // A 12 pt glyph at (100, 50), upright in a y-down page: local x runs right, local y runs down.
        var m = new PdfMatrix(12, 0, 0, -12, 100, 50);
        LineFrame frame = LineFrame.Create(m, 1.0)!.Value;
        Assert.True(frame.TryPlace(new PdfMatrix(12, 0, 0, -12, 130, 50), out double u, out double v, out double size));
        Assert.Equal(30 / 12.0 * frame.Scale, u, 6);
        Assert.Equal(0, v, 6);
        Assert.Equal(frame.Scale, size, 6);
        // A glyph of another size sharing the matrix is the same frame; a turned one is not.
        Assert.True(frame.TryPlace(new PdfMatrix(6, 0, 0, -6, 130, 50), out _, out _, out double half));
        Assert.Equal(frame.Scale / 2, half, 6);
        Assert.False(frame.TryPlace(new PdfMatrix(0, 12, 12, 0, 130, 50), out _, out _, out _));
    }
}
