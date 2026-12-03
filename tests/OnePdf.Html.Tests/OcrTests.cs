using System.Text;
using OnePdf.Html.Ocr;

namespace OnePdf.Html.Tests;

/// <summary>The text-layer rules and the recognising text source, on committed scans and on small generated pages.</summary>
public class OcrTests
{
    private static readonly string Sample = "The harbour tides follow the moon and the old pilots kept their own tables of high and low water. " +
        "Every spring the orchard behind the mill drops its blossom on the water and the children race paper boats down the race. " +
        "The ledger shows a small surplus in the third quarter mostly from repairs that were postponed rather than avoided.";

    private const string Helvetica = "/Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >>";

    private static string ScanPath(string name) => TestData.Of("eval", "scan", name);

    // --- the text-layer rules ---------------------------------------------------------------------------------------------------------------------

    private sealed class Recorder : IPdfHtmlTextSource
    {
        internal PdfHtmlTextLayerAssessment? Result { get; private set; }

        public PdfHtmlPageText GetPageText(PdfHtmlTextRequest request, CancellationToken cancellationToken)
        {
            Result = PdfHtmlTextSources.Assess(request, cancellationToken);
            return PdfHtmlTextSources.TextLayer.GetPageText(request, cancellationToken);
        }
    }

    private static PdfHtmlTextLayerAssessment Assess(byte[] pdf, int page = 0)
    {
        var r = new Recorder();
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { TextSource = r });
        c.Analyze(page);
        return r.Result!;
    }

    private static byte[] TextPage(string text, string fontDictionary = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>")
    {
        // Wrapped into lines of about 60 characters.
        var content = new StringBuilder("BT /F1 10 Tf 12 TL 20 580 Td\n");
        int i = 0;
        while (i < text.Length)
        {
            int len = Math.Min(60, text.Length - i);
            int cut = i + len >= text.Length ? len : text.LastIndexOf(' ', i + len - 1, len) - i;
            if (cut <= 0)
            {
                cut = len;
            }

            content.Append('(').Append(text.AsSpan(i, cut).ToString().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal)).Append(") Tj T*\n");
            i += cut;
            while (i < text.Length && text[i] == ' ')
            {
                i++;
            }
        }

        content.Append("ET\n");
        return RawPdf.Build(content.ToString(), "/Font << /F1 " + fontDictionary + " >>", 400, 600);
    }

    [Fact]
    public void OrdinaryTextIsUsable()
    {
        PdfHtmlTextLayerAssessment a = Assess(TextPage(Sample));
        Assert.Equal(PdfHtmlTextLayerVerdict.Usable, a.Verdict);
        Assert.True(a.IsUsable);
        Assert.False(a.NeedsRecognition);
    }

    [Fact]
    public void ARepeatedCodeTableIsUsable()
    {
        // Identifiers and abbreviations (digits among letters, words with no vowel) repeated on every row are not a broken map.
        var rows = new StringBuilder();
        for (int i = 0; i < 30; i++)
        {
            rows.Append("ORD").Append(1200 + i).Append(".FE 12/24/96 96-9").Append(i % 10).Append("-NG BNPL AL TX City of Springfield Police ");
        }

        Assert.Equal(PdfHtmlTextLayerVerdict.Usable, Assess(TextPage(rows.ToString())).Verdict);
    }

    [Fact]
    public void AWrongCharacterMapThatKeepsSpacesIsGarbled()
    {
        // A substitution of letters: the page reads as words but not as any language.
        const string from = "abcdefghijklmnopqrstuvwxyz";
        const string to = "qwkzpxbcjthvmdgfrlsynouaie";
        var sb = new StringBuilder();
        foreach (char c in Sample.ToLowerInvariant())
        {
            int i = from.IndexOf(c, StringComparison.Ordinal);
            sb.Append(i >= 0 ? to[i] : c);
        }

        PdfHtmlTextLayerAssessment a = Assess(TextPage(sb.ToString()));
        Assert.Equal(PdfHtmlTextLayerVerdict.Garbled, a.Verdict);
        Assert.Equal("implausible-letters", a.Code);
    }

    [Fact]
    public void OffsetGlyphNumbersAreGarbled()
    {
        // "This is a test" shown through a font whose codes are glyph numbers plus 29 reads as digits and capitals.
        var sb = new StringBuilder();
        foreach (char c in Sample)
        {
            sb.Append(c == ' ' ? ' ' : (char)(c - 29 > 32 ? c - 29 : c));
        }

        Assert.Equal(PdfHtmlTextLayerVerdict.Garbled, Assess(TextPage(sb.ToString())).Verdict);
    }

    [Fact]
    public void WordsRunTogetherAreGarbled()
    {
        PdfHtmlTextLayerAssessment a = Assess(TextPage(Sample.Replace(" ", string.Empty, StringComparison.Ordinal)));
        Assert.Equal(PdfHtmlTextLayerVerdict.Garbled, a.Verdict);
    }

    private static string Differences(string glyphNames) =>
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding << /Type /Encoding /BaseEncoding /WinAnsiEncoding /Differences [65 " + glyphNames + "] >> >>";

    [Fact]
    public void PrivateUseReplacementAndMojibakeCharactersAreGarbled()
    {
        string shown = string.Concat(Enumerable.Repeat("ABCD ", 40));
        PdfHtmlTextLayerAssessment pua = Assess(TextPage(shown, Differences("/uniE000 /uniE001 /uniE002 /uniE003")));
        Assert.Equal("private-use-characters", pua.Code);

        PdfHtmlTextLayerAssessment repl = Assess(TextPage(shown, Differences("/uniFFFD /uniFFFD /uniFFFD /uniFFFD")));
        Assert.Equal("replacement-characters", repl.Code);

        // UTF-8 bytes read as Windows-1252: A-tilde then copyright sign, and so on.
        PdfHtmlTextLayerAssessment moji = Assess(TextPage(shown, Differences("/Atilde /copyright /Atilde /ordfeminine")));
        Assert.Equal(PdfHtmlTextLayerVerdict.Garbled, moji.Verdict);
        Assert.Equal("mojibake", moji.Code);
    }

    [Fact]
    public void AFewBadCharactersAmongGoodTextAreTolerated()
    {
        // Two letters in a hundred have no Unicode value: a symbol here and there, not a broken page.
        string shown = Sample + " ABCD ABCD";
        Assert.Equal(PdfHtmlTextLayerVerdict.Usable, Assess(TextPage(shown, Differences("/uniFFFD /uniFFFD /uniFFFD /uniFFFD"))).Verdict);
    }

    [Fact]
    public void ABlankPageIsEmptyNotScanned()
    {
        byte[] pdf = RawPdf.Build(string.Empty, string.Empty, 200, 200);
        PdfHtmlTextLayerAssessment a = Assess(pdf);
        Assert.Equal(PdfHtmlTextLayerVerdict.Empty, a.Verdict);
        Assert.False(a.NeedsRecognition);
    }

    [Fact]
    public void APictureWithNothingOnItIsEmpty()
    {
        string image = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /ASCIIHexDecode", "FFFF FFFF>");
        byte[] pdf = RawPdf.Build("q 200 0 0 200 0 0 cm /Im1 Do Q", "/XObject << /Im1 5 0 R >>", 200, 200, image);
        Assert.Equal(PdfHtmlTextLayerVerdict.Empty, Assess(pdf).Verdict);
    }

    [Fact]
    public void UnmappedGlyphsOutsideTheTextLayerAreNotCopied()
    {
        // Form field values drawn by appearance streams belong to no word of the page's text, and their font has no Unicode values:
        // they are drawn but add no characters to the text a reader copies.
        using var ms = new MemoryStream();
        PdfHtml.Convert(new MemoryStream(File.ReadAllBytes(TestData.Of("eval", "files", "raw-appearance-widgets.pdf"))), ms, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout });
        string html = Encoding.UTF8.GetString(ms.ToArray());
        string markup = System.Text.RegularExpressions.Regex.Replace(html, @"<(style|script|svg|head)\b.*?</\1>", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
        string text = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(markup, "<[^>]*>", string.Empty));
        Assert.DoesNotContain(text, c => c is >= '\uE000' and <= '\uF8FF');
        Assert.Contains("data-g=\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TinyImagesAreNotAScan()
    {
        // The colour-space page has three 2 by 2 pictures and no text. They cannot hold a page of text, so the page is not drawn for
        // a check and not given to the recogniser.
        PdfHtmlTextLayerAssessment a = Assess(File.ReadAllBytes(TestData.Of("generated", "colour-spaces.pdf")));
        Assert.Equal(PdfHtmlTextLayerVerdict.Empty, a.Verdict);
        Assert.False(a.NeedsRecognition);
        Assert.Equal("empty-page", a.Code);
    }

    [Theory]
    [InlineData("scan-article.pdf")]
    [InlineData("scan-tables.pdf")]
    [InlineData("scan-cyrillic-article.pdf")]
    public void APictureOfTextIsAScan(string file)
    {
        PdfHtmlTextLayerAssessment a = Assess(File.ReadAllBytes(ScanPath(file)));
        Assert.Equal(PdfHtmlTextLayerVerdict.NoText, a.Verdict);
        Assert.True(a.NeedsRecognition);
    }

    [Theory]
    [InlineData("broken-no-map-article.pdf", "replacement-characters")]
    [InlineData("broken-private-use-lists.pdf", "private-use-characters")]
    [InlineData("broken-scrambled-report.pdf", "unreadable-words")]
    public void BrokenLayersAreGarbled(string file, string code)
    {
        PdfHtmlTextLayerAssessment a = Assess(File.ReadAllBytes(ScanPath(file)));
        Assert.Equal(PdfHtmlTextLayerVerdict.Garbled, a.Verdict);
        Assert.Equal(code, a.Code);
    }

    [Theory]
    [InlineData("eval/files/chrome-single-column-en.pdf")]
    [InlineData("eval/files/tex-article.pdf")]
    [InlineData("realworld/scanned-ocr-01-gov000236.pdf")]
    [InlineData("realworld/scanned-ocr-10-gov252693.pdf")]
    [InlineData("realworld/table-02-gov546318.pdf")]
    [InlineData("realworld/table-01-gov672231.pdf")]
    public void GoodTextLayersAreKept(string relative)
    {
        PdfHtmlTextLayerAssessment a = Assess(File.ReadAllBytes(TestData.Of(relative.Split('/'))));
        Assert.True(a.IsUsable, relative + ": " + a.Code);
    }

    // An invisible layer over a picture is used only where the picture has ink.
    private static byte[] PictureWithInvisibleText(string textAt)
    {
        using PdfDocument scan = PdfDocument.Open(ScanPath("scan-article.pdf"));
        PdfPage page = scan.Pages[0];
        PdfStream im = (PdfStream)page.Resources.GetDictionary("XObject")!.Get("Im0")!;
        string jpeg = Encoding.Latin1.GetString(im.GetRawBytes().Span);
        string image = RawPdf.Stream($"/Type /XObject /Subtype /Image /Width {im.Dictionary.GetInt("Width")} /Height {im.Dictionary.GetInt("Height")} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /DCTDecode", jpeg);
        double w = page.MediaBox.Width;
        double h = page.MediaBox.Height;
        string content = FormattableString.Invariant($"q {w} 0 0 {h} 0 0 cm /Im0 Do Q BT /F1 20 Tf 3 Tr {textAt} Td (The harbour) Tj ET");
        return RawPdf.Build(content, "/XObject << /Im0 5 0 R >> /Font << /F1 << /Type /Font /Subtype /Type1 /BaseFont /Helvetica >> >>", w, h, image);
    }

    [Fact]
    public void InvisibleTextOverInkIsUsedAndOffInkIsNot()
    {
        // The heading of the scanned article stands near the top left; the lower right of the page is empty paper.
        using PdfDocument scan = PdfDocument.Open(ScanPath("scan-article.pdf"));
        double h = scan.Pages[0].MediaBox.Height;
        PdfHtmlTextLayerAssessment onInk = Assess(PictureWithInvisibleText(FormattableString.Invariant($"36 {h - 36 - 20}")));
        Assert.True(onInk.IsUsable, onInk.Code);
        PdfHtmlTextLayerAssessment off = Assess(PictureWithInvisibleText("36 12"));
        Assert.Equal(PdfHtmlTextLayerVerdict.Misplaced, off.Verdict);
        Assert.Equal("text-off-ink", off.Code);
    }

    [Fact]
    public void InvisibleTextWithNoPictureIsUsable()
    {
        byte[] pdf = RawPdf.Build("BT /F1 12 Tf 3 Tr 20 100 Td (Invoice number 20931 was issued on the fourth of March to the customer named below) Tj ET", Helvetica, 400, 200);
        Assert.True(Assess(pdf).IsUsable);
    }

    // --- the recognising source ---------------------------------------------------------------------------------------------------------------------

    private static readonly Lazy<OcrTextSource> Shared = new(() => new OcrTextSource());

    private static string Truth(string name) => File.ReadAllText(ScanPath(name));

    private static string HtmlText(byte[] pdf, PdfHtmlMode mode, IPdfHtmlTextSource? source, out IReadOnlyList<PdfHtmlDiagnostic> diagnostics)
    {
        using var ms = new MemoryStream();
        PdfHtmlResult r = PdfHtml.Convert(new MemoryStream(pdf), ms, new PdfHtmlOptions { Mode = mode, TextSource = source });
        diagnostics = r.Diagnostics;
        string html = Encoding.UTF8.GetString(ms.ToArray());
        html = System.Text.RegularExpressions.Regex.Replace(html, @"<(style|script|svg|head)\b.*?</\1>", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
        // What a reader neither selects nor hears: the page's own glyphs, drawn from private-use characters under the recognised text.
        html = System.Text.RegularExpressions.Regex.Replace(html, @"<(span|div)\b[^>]*aria-hidden=""true""[^>]*>.*?</\1>", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
        html = System.Text.RegularExpressions.Regex.Replace(html, @"</(p|h[1-6]|li|td|th|tr|div|section)>|<(li|ul|ol)\b[^>]*>|<br\s*/?>", "\n");
        return System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", string.Empty));
    }

    private static double ContentError(string truth, string observed) => TextMetricsForTests.Content(truth, observed);

    [Theory]
    [InlineData("broken-private-use-lists.pdf", true)]
    [InlineData("broken-no-map-report.pdf", true)]
    public void GlyphsWithoutUnicodeAreDrawnButNeverCopied(string file, bool recognise)
    {
        // A page whose layer is broken keeps drawing its own glyphs; the characters that stand for them are generated content,
        // so no private-use character is in the text a reader selects (no aria-hidden stripping needed to see that).
        using var ms = new MemoryStream();
        PdfHtml.Convert(new MemoryStream(File.ReadAllBytes(ScanPath(file))), ms, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, TextSource = recognise ? Shared.Value : null });
        string html = Encoding.UTF8.GetString(ms.ToArray());
        string markup = System.Text.RegularExpressions.Regex.Replace(html, @"<(style|script|svg|head)\b.*?</\1>", " ", System.Text.RegularExpressions.RegexOptions.Singleline);
        markup = System.Text.RegularExpressions.Regex.Replace(markup, @"</(p|h[1-6]|li|td|th|tr|div|section)>|<br\s*/?>", "\n");
        string text = System.Net.WebUtility.HtmlDecode(System.Text.RegularExpressions.Regex.Replace(markup, "<[^>]*>", string.Empty));
        Assert.DoesNotContain(text, c => c is >= '\uE000' and <= '\uF8FF');
        Assert.Contains("data-g=\"", html, StringComparison.Ordinal);
        Assert.Contains("::before{content:attr(data-g)}", html, StringComparison.Ordinal);
        if (recognise)
        {
            string truth = Truth(file.Contains("-lists", StringComparison.Ordinal) ? "scan-lists.truth.txt" : file.Contains("-report", StringComparison.Ordinal) ? "scan-report.truth.txt" : "scan-article.truth.txt");
            Assert.True(ContentError(truth, text) < 0.05, "recognised text of " + file);
        }
    }

    [Theory]
    [InlineData("scan-article.pdf", PdfHtmlMode.Semantic)]
    [InlineData("scan-article.pdf", PdfHtmlMode.FixedLayout)]
    [InlineData("scan-greek-article.pdf", PdfHtmlMode.Semantic)]
    [InlineData("scan-cyrillic-article.pdf", PdfHtmlMode.FixedLayout)]
    [InlineData("scan-lists.pdf", PdfHtmlMode.Semantic)]
    [InlineData("broken-no-map-article.pdf", PdfHtmlMode.Semantic)]
    [InlineData("broken-private-use-lists.pdf", PdfHtmlMode.FixedLayout)]
    [InlineData("broken-scrambled-article.pdf", PdfHtmlMode.Semantic)]
    public void ScansAndBrokenLayersGetTheirRealText(string file, PdfHtmlMode mode)
    {
        string truthName = file.StartsWith("broken-", StringComparison.Ordinal) ? "scan-" + file[(file.LastIndexOf('-') + 1)..].Replace(".pdf", ".truth.txt", StringComparison.Ordinal) : file.Replace(".pdf", ".truth.txt", StringComparison.Ordinal);
        string text = HtmlText(File.ReadAllBytes(ScanPath(file)), mode, Shared.Value, out IReadOnlyList<PdfHtmlDiagnostic> diagnostics);
        // Semantic output writes list markers as list structure, not as text: leave bullets and numbers out of the truth there.
        string truth = mode == PdfHtmlMode.Semantic
            ? string.Join(' ', Truth(truthName).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w != "\u2022" && !System.Text.RegularExpressions.Regex.IsMatch(w, @"^\d+\.$")))
            : Truth(truthName);
        Assert.True(ContentError(truth, text) < 0.05, $"{file} {mode}: {text}");
        Assert.Contains(diagnostics, d => d.Code == "ocr-page");
    }

    [Fact]
    public void AGoodTextLayerIsNeverRecognisedInAuto()
    {
        byte[] pdf = File.ReadAllBytes(TestData.Of("eval", "files", "chrome-single-column-en.pdf"));
        string with = HtmlText(pdf, PdfHtmlMode.Semantic, Shared.Value, out IReadOnlyList<PdfHtmlDiagnostic> diagnostics);
        string without = HtmlText(pdf, PdfHtmlMode.Semantic, null, out _);
        Assert.Equal(without, with);
        Assert.DoesNotContain(diagnostics, d => d.Code.StartsWith("ocr", StringComparison.Ordinal));
    }

    [Fact]
    public void NeverLeavesAScanWithoutText()
    {
        using var source = new OcrTextSource(new OcrTextSourceOptions { Mode = OcrMode.Never });
        string text = HtmlText(File.ReadAllBytes(ScanPath("scan-article.pdf")), PdfHtmlMode.Semantic, source, out IReadOnlyList<PdfHtmlDiagnostic> diagnostics);
        Assert.DoesNotContain("harbour", text, StringComparison.Ordinal);
        Assert.DoesNotContain(diagnostics, d => d.Code.StartsWith("ocr", StringComparison.Ordinal));
    }

    [Fact]
    public void AlwaysRecognisesAPageThatHasText()
    {
        byte[] pdf = TextPage(Sample);
        using var source = new OcrTextSource(new OcrTextSourceOptions { Mode = OcrMode.Always });
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, new PdfHtmlOptions { TextSource = source });
        PdfHtmlPageAnalysis a = c.Analyze(0);
        Assert.Equal(PdfHtmlTextOrigin.Recognized, a.Text.Origin);
        Assert.Contains(a.Diagnostics, d => d.Code == "ocr-page");
    }

    [Fact]
    public void ARecognisedPageHasGeometryOnTheInk()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(File.ReadAllBytes(ScanPath("scan-article.pdf")), new PdfHtmlOptions { TextSource = Shared.Value });
        PdfHtmlPageAnalysis a = c.Analyze(0);
        Assert.Equal(PdfHtmlTextOrigin.Recognized, a.Text.Origin);

        // The heading "The harbour" is the first line, near the top left, in a larger size than the paragraphs.
        PdfHtmlTextLine first = a.Text.Blocks[0].Lines[0];
        Assert.Equal("The harbour", first.Text);
        Assert.True(first.Bounds.Left is > 30 and < 60, first.Bounds.ToString());
        Assert.True(first.Bounds.Top > a.Height - 70, first.Bounds.ToString());
        double heading = first.Words[0].FontSize;
        double body = a.Text.Blocks[^1].Lines[0].Words[0].FontSize;
        Assert.InRange(heading, 17, 23);
        Assert.InRange(body, 8.5, 11.5);
        foreach (PdfHtmlTextBlock b in a.Text.Blocks)
        {
            foreach (PdfHtmlTextLine l in b.Lines)
            {
                Assert.True(l.Bounds.Left >= 0 && l.Bounds.Right <= a.Width && l.Bounds.Bottom >= 0 && l.Bounds.Top <= a.Height);
                Assert.All(l.Words, w => Assert.True(w.IsVisible));
            }
        }
    }

    [Fact]
    public void RecognisedTablesComeWithTheirGrid()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(File.ReadAllBytes(ScanPath("scan-tables.pdf")), new PdfHtmlOptions { TextSource = Shared.Value });
        PdfHtmlPageAnalysis a = c.Analyze(0);
        PdfHtmlTextTable t = Assert.Single(a.Text.Tables);
        Assert.True(t.Rows >= 5 && t.Columns >= 3, $"{t.Rows}x{t.Columns}");
        Assert.Contains(t.Cells, x => x.Words.Any(w => w.Text == "North"));
        if (t.BlockIndex >= 0)
        {
            Assert.True(a.Text.Blocks[t.BlockIndex].IsTable);
        }
    }

    [Theory]
    [InlineData("scan-chrome-cjk-ja.pdf", 0.05)]
    [InlineData("scan-chrome-cjk-ja-vertical.pdf", 0.05)]
    [InlineData("scan-chrome-cjk-ko.pdf", 0.05)]
    [InlineData("scan-cjk-03-zen17338282.pdf", 0.05)]
    [InlineData("scan-chrome-rtl-arabic.pdf", 0.2)]
    [InlineData("scan-chrome-rtl-hebrew.pdf", 0.1)]
    [InlineData("scan-rtl-06-zen21756935.pdf", 0.1)]
    public void ScriptFamilyModelsReadTheirScripts(string file, double bound)
    {
        // The test project references the Chinese/Japanese/Korean, Arabic and Hebrew model packages, so the default engine reads these scans.
        string text = HtmlText(File.ReadAllBytes(ScanPath(file)), PdfHtmlMode.Semantic, Shared.Value, out IReadOnlyList<PdfHtmlDiagnostic> diagnostics);
        Assert.True(TextMetricsForTests.Characters(Truth(file.Replace(".pdf", ".truth.txt", StringComparison.Ordinal)), text) < bound, $"{file}: {text}");
        Assert.Contains(diagnostics, d => d.Code == "ocr-page");
    }

    [Fact]
    public void LanguagesNameTheScriptsToRead()
    {
        // A language whose script has no model installed (Thai: no family package covers it) is left unread, with a warning.
        using var source = new OcrTextSource(new OcrTextSourceOptions { Languages = ["th"] });
        using PdfHtmlConverter c = PdfHtmlConverter.Open(File.ReadAllBytes(ScanPath("scan-article.pdf")), new PdfHtmlOptions { TextSource = source });
        PdfHtmlPageAnalysis a = c.Analyze(0);
        Assert.Empty(a.Text.Blocks);
        Assert.Contains(a.Diagnostics, d => d.Code == "ocr-language-unsupported" && d.Severity == PdfSeverity.Warning);

        // One readable language among them is enough.
        using var mixed = new OcrTextSource(new OcrTextSourceOptions { Languages = ["th", "en-GB"] });
        using PdfHtmlConverter c2 = PdfHtmlConverter.Open(File.ReadAllBytes(ScanPath("scan-article.pdf")), new PdfHtmlOptions { TextSource = mixed });
        Assert.NotEmpty(c2.Analyze(0).Text.Blocks);

        // An installed family is read when named, and a Latin page named as Japanese is not read as Latin.
        using var ja = new OcrTextSource(new OcrTextSourceOptions { Languages = ["ja"] });
        using PdfHtmlConverter c3 = PdfHtmlConverter.Open(File.ReadAllBytes(ScanPath("scan-chrome-cjk-ja.pdf")), new PdfHtmlOptions { TextSource = ja });
        string text = string.Concat(c3.Analyze(0).Text.Blocks.SelectMany(b => b.Lines).SelectMany(l => l.Words).Select(w => w.Text));
        Assert.Contains("人間", text, StringComparison.Ordinal);
    }

    [Fact]
    public void OptionsAreChecked()
    {
        Assert.Throws<ArgumentException>(() => new OcrTextSource(new OcrTextSourceOptions { Languages = ["not a tag"] }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OcrTextSource(new OcrTextSourceOptions { RenderDpi = 50 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OcrTextSource(new OcrTextSourceOptions { MaxConcurrentPages = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OcrTextSource(new OcrTextSourceOptions { MinWordConfidence = 2 }));
        Assert.Throws<ArgumentNullException>(() => new OcrTextSource(null!));
    }

    [Fact]
    public void ACancelledTokenStopsRecognition()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(File.ReadAllBytes(ScanPath("scan-article.pdf")), new PdfHtmlOptions { TextSource = Shared.Value });
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => c.Analyze(0, cts.Token));
    }

    [Fact]
    public void AHugePageIsDrawnSmallerNotRefused()
    {
        // A 100 inch square page at 300 dpi would be 900 million pixels.
        string image = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /ASCIIHexDecode", "00FF FF00>");
        byte[] big = RawPdf.Build("q 1000 0 0 1000 0 0 cm /Im1 Do Q", "/XObject << /Im1 5 0 R >>", 1000, 1000, image);
        using var source = new OcrTextSource(new OcrTextSourceOptions { Mode = OcrMode.Always, MaxPixels = 4_000_000 });
        using PdfHtmlConverter c = PdfHtmlConverter.Open(big, new PdfHtmlOptions { TextSource = source });
        Assert.Contains(c.Analyze(0).Diagnostics, d => d.Code == "ocr-dpi-reduced");

        // So large that even 36 dpi would pass the limit: the page keeps what text it has and says why.
        byte[] huge = RawPdf.Build("q 7200 0 0 7200 0 0 cm /Im1 Do Q", "/XObject << /Im1 5 0 R >>", 7200, 7200, image);
        using var small = new OcrTextSource(new OcrTextSourceOptions { Mode = OcrMode.Always, MaxPixels = 1_000_000 });
        using PdfHtmlConverter c2 = PdfHtmlConverter.Open(huge, new PdfHtmlOptions { TextSource = small });
        Assert.Contains(c2.Analyze(0).Diagnostics, d => d.Code == "ocr-page-too-large");
    }

    [Fact]
    public void OutputDoesNotDependOnParallelism()
    {
        byte[] pdf = File.ReadAllBytes(ScanPath("scan-report.pdf"));
        string[] outputs = new string[3];
        var configs = new (int Pages, int PerPage)[] { (1, 1), (2, 4), (1, 0) };
        for (int i = 0; i < configs.Length; i++)
        {
            using var source = new OcrTextSource(new OcrTextSourceOptions { MaxConcurrentPages = configs[i].Pages, MaxDegreeOfParallelismPerPage = configs[i].PerPage });
            outputs[i] = RawHtml(pdf, source);
        }

        Assert.Equal(outputs[0], outputs[1]);
        Assert.Equal(outputs[0], outputs[2]);
        Assert.Equal(outputs[0], RawHtml(pdf, Shared.Value));
    }

    private static string RawHtml(byte[] pdf, IPdfHtmlTextSource source)
    {
        var sb = new StringBuilder();
        foreach (PdfHtmlMode mode in new[] { PdfHtmlMode.Semantic, PdfHtmlMode.FixedLayout })
        {
            using var ms = new MemoryStream();
            PdfHtml.Convert(new MemoryStream(pdf), ms, new PdfHtmlOptions { Mode = mode, TextSource = source });
            sb.Append(Encoding.UTF8.GetString(ms.ToArray()));
        }

        return sb.ToString();
    }

    [Fact]
    public async Task PagesRecogniseInParallelOnOneSharedSource()
    {
        byte[] pdf = File.ReadAllBytes(ScanPath("scan-columns.pdf"));
        string expected = RawHtml(pdf, Shared.Value);
        string[] results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => RawHtml(pdf, Shared.Value))));
        Assert.All(results, r => Assert.Equal(expected, r));
    }

    // --- the command line -----------------------------------------------------------------------------------------------------------------------

    private static (int Code, string Err) Cli(params string[] args)
    {
        var err = new StringWriter();
        using var stdout = new MemoryStream();
        int code = Tool.Cli.Run(args, new MemoryStream(), stdout, new StringWriter(), err, CancellationToken.None);
        return (code, err.ToString());
    }

    [Fact]
    public void TheCommandLineTakesOcrFlags()
    {
        string dir = ConverterTests.NewTempDir();
        try
        {
            string pdf = ScanPath("scan-lists.pdf");
            string auto = Path.Combine(dir, "auto.html");
            Assert.Equal(0, Cli(pdf, "-o", auto, "-q").Code);
            Assert.Contains("Spade", File.ReadAllText(auto), StringComparison.Ordinal);

            string never = Path.Combine(dir, "never.html");
            Assert.Equal(0, Cli(pdf, "-o", never, "--ocr", "never", "-q").Code);
            Assert.DoesNotContain("Spade", File.ReadAllText(never), StringComparison.Ordinal);

            string fixedPage = Path.Combine(dir, "fixed.html");
            Assert.Equal(0, Cli(pdf, "-o", fixedPage, "-m", "fixed", "--ocr", "always", "--ocr-lang", "en,de", "-q").Code);
            Assert.Contains("Spade", File.ReadAllText(fixedPage), StringComparison.Ordinal);

            var (code, err) = Cli(pdf, "-o", Path.Combine(dir, "ja.html"), "--ocr-lang", "th", "-v");
            Assert.Equal(0, code);
            Assert.Contains("ocr-language-unsupported", err, StringComparison.Ordinal);

            Assert.Equal(2, Cli(pdf, "--ocr", "sometimes").Code);
            Assert.Equal(2, Cli(pdf, "--ocr-lang", "not a tag").Code);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TheCoreAssemblyHasNoRecognizerOrModels()
    {
        foreach (System.Reflection.AssemblyName n in typeof(PdfHtml).Assembly.GetReferencedAssemblies())
        {
            Assert.DoesNotContain("OneOcr", n.Name, StringComparison.Ordinal);
        }
    }
}

/// <summary>The content error rate of the extraction scorer: both texts split into tokens, sorted, joined, and compared by edit distance over the truth's length.</summary>
internal static class TextMetricsForTests
{
    internal static double Content(string truth, string observed)
    {
        string a = Sorted(truth);
        string b = Sorted(observed);
        if (a.Length == 0)
        {
            return b.Length == 0 ? 0 : 1;
        }

        return (double)Distance(a, b) / a.Length;
    }

    /// <summary>Order-free character error with spaces ignored: the right measure for scripts written without word spaces.</summary>
    internal static double Characters(string truth, string observed)
    {
        string a = SortedCharacters(truth);
        string b = SortedCharacters(observed);
        return a.Length == 0 ? (b.Length == 0 ? 0 : 1) : (double)Distance(a, b) / a.Length;
    }

    private static string SortedCharacters(string s)
    {
        char[] c = s.Where(ch => !char.IsWhiteSpace(ch)).ToArray();
        Array.Sort(c);
        return new string(c);
    }

    private static string Sorted(string s)
    {
        string[] t = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        Array.Sort(t, StringComparer.Ordinal);
        return string.Join(' ', t);
    }

    private static int Distance(string a, string b)
    {
        int[] prev = new int[b.Length + 1];
        int[] cur = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            }

            (prev, cur) = (cur, prev);
        }

        return prev[b.Length];
    }
}
