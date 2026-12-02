using System.Text;
using OneImage;

namespace OnePdf.Html.Tests;

/// <summary>Each construct of the fixed-layout composer on a small generated page: it must come out as markup, not as a page picture.</summary>
public class FixedVectorTests
{
    private const string NoPicture = "class=\"bg\"";

    private static string Page(string content, string resources = "", params string[] objects) =>
        RawPdf.Fixed(RawPdf.Build(content, resources, 200, 200, objects));

    [Fact]
    public void PathsAreSvgWithoutAPagePicture()
    {
        string html = Page("1 0 0 rg 20 20 80 60 re f 0 0 1 RG 4 w 1 J 1 j [6 3] 2 d 20 120 m 100 180 l 180 120 l S");
        Assert.DoesNotContain(NoPicture, html, StringComparison.Ordinal);
        Assert.DoesNotContain("<img", html, StringComparison.Ordinal);
        Assert.Contains("<svg class=\"v\"", html, StringComparison.Ordinal);
        Assert.Contains("fill:#f00", html, StringComparison.Ordinal);
        Assert.Contains("stroke:#00f", html, StringComparison.Ordinal);
        Assert.Contains("stroke-linecap:round", html, StringComparison.Ordinal);
        Assert.Contains("stroke-linejoin:round", html, StringComparison.Ordinal);
        Assert.Contains("stroke-dasharray:", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PathDataIsCompact()
    {
        // 200 pt page at 96 dpi: x = pt * 4/3, y = (200 - pt) * 4/3.
        string html = Page("10 10 m 50 10 l 50 50 l 10 50 l h f");
        Assert.Contains("d=\"M13.33 253.33H66.67V200H13.33Z\"", html, StringComparison.Ordinal);
        html = Page("10 10 m 20 20 30 10 40 20 c 50 30 60 20 70 30 c S");
        Assert.Contains("d=\"M13.33 253.33C26.67 240 40 253.33 53.33 240 66.67 226.67 80 240 93.33 226.67\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void EvenOddFillIsKept()
    {
        string html = Page("0 g 10 10 100 100 re 40 40 40 40 re f*");
        Assert.Contains("fill-rule:evenodd", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ClipsBecomeClipPaths()
    {
        string html = Page("20 20 60 60 re W n 1 0 0 rg 0 0 200 200 re f");
        Assert.Contains("<clipPath", html, StringComparison.Ordinal);
        Assert.Contains("clip-path=\"url(#c1_", html, StringComparison.Ordinal);
    }

    [Fact]
    public void AClipThatCoversThePageIsDropped()
    {
        string html = Page("0 0 200 200 re W n 1 0 0 rg 0 0 50 50 re f");
        Assert.DoesNotContain("<clipPath", html, StringComparison.Ordinal);
    }

    [Fact]
    public void AxialAndRadialShadingsBecomeGradients()
    {
        const string fn = "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >>";
        string resources = $"/Shading << /S1 << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 200 0] /Extend [true true] {fn} >> /S2 << /ShadingType 3 /ColorSpace /DeviceRGB /Coords [100 100 0 100 100 80] /Extend [false false] {fn} >> >>";
        string html = Page("/S1 sh q 0 0 200 100 re W n /S2 sh Q", resources);
        Assert.Contains("<linearGradient", html, StringComparison.Ordinal);
        Assert.Contains("<radialGradient", html, StringComparison.Ordinal);
        Assert.DoesNotContain(NoPicture, html, StringComparison.Ordinal);
    }

    [Fact]
    public void ShadingPatternFillsAreGradients()
    {
        const string fn = "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 1 0] /C1 [0 0.5 0] /N 1 >>";
        string resources = $"/Pattern << /P1 << /PatternType 2 /Shading << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 0 200] /Extend [true true] {fn} >> >> >>";
        string html = Page("/Pattern cs /P1 scn 20 20 160 160 re f", resources);
        Assert.Contains("<linearGradient", html, StringComparison.Ordinal);
        Assert.Contains("fill:url(#g1_", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TilingPatternsBecomeSvgPatterns()
    {
        string cell = RawPdf.Stream("/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 20 20] /XStep 20 /YStep 20 /Resources << >>", "1 0 0 rg 0 0 10 10 re f 0 0 1 rg 10 10 10 10 re f");
        string html = Page("/Pattern cs /P1 scn 10 10 180 180 re f", "/Pattern << /P1 5 0 R >>", cell);
        Assert.Contains("<pattern ", html, StringComparison.Ordinal);
        Assert.Contains("patternTransform=", html, StringComparison.Ordinal);
        Assert.DoesNotContain(NoPicture, html, StringComparison.Ordinal);
    }

    [Fact]
    public void ConstantAlphaAndBlendModesAreWritten()
    {
        string html = Page("/G1 gs 1 0 0 rg 10 10 100 100 re f /G2 gs 0 0 1 rg 60 60 100 100 re f",
            "/ExtGState << /G1 << /ca 0.5 >> /G2 << /BM /Multiply >> >>");
        Assert.Contains("fill-opacity:.5", html, StringComparison.Ordinal);
        Assert.Contains("mix-blend-mode:multiply", html, StringComparison.Ordinal);
    }

    [Fact]
    public void TransparencyGroupsKeepTheirOpacity()
    {
        string form = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /I true >> /Resources << >>", "1 0 0 rg 20 20 100 100 re f 0 1 0 rg 60 60 100 100 re f");
        string html = Page("/G1 gs /Fm1 Do", "/ExtGState << /G1 << /ca 0.4 >> >> /XObject << /Fm1 5 0 R >>", form);
        Assert.Contains("opacity=\".4\"", html, StringComparison.Ordinal);
        Assert.Contains("isolation:isolate", html, StringComparison.Ordinal);
    }

    [Fact]
    public void SoftMasksBecomeMasks()
    {
        string maskForm = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS /DeviceGray >> /Resources << >>", "0.5 g 0 0 200 200 re f 1 g 50 50 100 100 re f");
        string html = Page("/G1 gs 1 0 0 rg 0 0 200 200 re f",
            "/ExtGState << /G1 << /SMask << /Type /Mask /S /Luminosity /G 5 0 R >> >> >>", maskForm);
        Assert.Contains("<mask id=", html, StringComparison.Ordinal);
        Assert.Contains("mask-type:luminance", html, StringComparison.Ordinal);
        Assert.Contains("mask=\"url(#m1_", html, StringComparison.Ordinal);
    }

    [Fact]
    public void ImagesArePngAndInlineImagesToo()
    {
        var pixels = new StringBuilder();
        for (int i = 0; i < 4; i++)
        {
            pixels.Append("FF0000 00FF00 0000FF FFFF00 ");
        }

        string image = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 4 /Height 4 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /ASCIIHexDecode", pixels + ">");
        string html = Page("q 100 0 0 100 20 20 cm /Im1 Do Q q 40 0 0 40 150 150 cm BI /W 2 /H 2 /CS /G /BPC 8 /F /AHx ID 00 80 80 FF > EI Q",
            "/XObject << /Im1 5 0 R >>", image);
        Assert.Contains("href=\"data:image/png;base64,", html, StringComparison.Ordinal);
        Assert.DoesNotContain(NoPicture, html, StringComparison.Ordinal);
        Assert.Equal(2, CountOf(html, "<use href=\"#h"));
    }

    [Fact]
    public void JpegImagesArePassedThrough()
    {
        var px = new Rgb24[64 * 64];
        for (int i = 0; i < px.Length; i++)
        {
            px[i] = new Rgb24((byte)(i % 64 * 4), (byte)(i / 64 * 4), 128);
        }

        byte[] jpeg;
        Image img = Image.FromPixels<Rgb24>(px, 64, 64);
        using (var ms = new MemoryStream())
        {
            img.Save(ms, JpegFormat.Instance);
            jpeg = ms.ToArray();
        }

        // A stream with binary data: build the object by hand.
        string body = $"<< /Type /XObject /Subtype /Image /Width 64 /Height 64 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n" + Encoding.Latin1.GetString(jpeg) + "\nendstream";
        string html = Page("q 150 0 0 150 20 20 cm /Im1 Do Q", "/XObject << /Im1 5 0 R >>", body);
        Assert.Contains("data:image/jpeg;base64,/9j/", html, StringComparison.Ordinal);
    }

    [Fact]
    public void StencilMasksTakeTheFillColour()
    {
        string stencil = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 8 /Height 8 /ImageMask true /BitsPerComponent 1 /Filter /ASCIIHexDecode", "AA 55 AA 55 AA 55 AA 55>");
        string html = Page("0 0.5 0 rg q 80 0 0 80 20 20 cm /Im1 Do Q", "/XObject << /Im1 5 0 R >>", stencil);
        Assert.Contains("href=\"data:image/png", html, StringComparison.Ordinal);
    }

    [Fact]
    public void SoftMaskedImagesKeepTheirOpacity()
    {
        string smask = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /ASCIIHexDecode", "00 FF FF 00>");
        string image = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /SMask 6 0 R /Filter /ASCIIHexDecode", "FF0000 00FF00 0000FF FFFF00>");
        string html = Page("q 100 0 0 100 20 20 cm /Im1 Do Q", "/XObject << /Im1 5 0 R >>", image, smask);
        Assert.Contains("href=\"data:image/png", html, StringComparison.Ordinal);
    }

    [Fact]
    public void RepeatedImagesAreWrittenOnce()
    {
        string image = RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /ASCIIHexDecode", "00 80 80 FF>");
        string html = Page("q 50 0 0 50 10 10 cm /Im1 Do Q q 50 0 0 50 100 10 cm /Im1 Do Q q 50 0 0 50 10 100 cm /Im1 Do Q", "/XObject << /Im1 5 0 R >>", image);
        Assert.Equal(3, CountOf(html, "<use href=\"#h"));
        Assert.Equal(1, CountOf(html, "data:image/png"));
    }

    [Fact]
    public void ShadingsTheBrowserCannotDrawFallBackToThePictureWithADiagnostic()
    {
        string fn = RawPdf.Stream("/FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1]", "{ 2 copy mul }");
        string html = RawPdf.Fixed(RawPdf.Build("/S1 sh", "/Shading << /S1 << /ShadingType 1 /ColorSpace /DeviceRGB /Domain [0 1 0 1] /Matrix [200 0 0 200 0 0] /Function 5 0 R >> >>", 200, 200, fn), out IReadOnlyList<PdfHtmlDiagnostic> diagnostics);
        Assert.Contains("href=\"data:image/", html, StringComparison.Ordinal);
        Assert.Contains(diagnostics, static d => d.Code == "raster-fallback" && d.Message.Contains("function-based shading", StringComparison.Ordinal));
    }

    [Fact]
    public void SoftMaskTransferFunctionsBecomeFilters()
    {
        string maskForm = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS /DeviceGray >> /Resources << >>", "0.5 g 0 0 200 200 re f 1 g 50 50 100 100 re f");
        string html = Page("/G1 gs 1 0 0 rg 0 0 200 200 re f",
            "/ExtGState << /G1 << /SMask << /Type /Mask /S /Luminosity /G 5 0 R /TR << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >> >> >> >>", maskForm);
        Assert.Contains("<feFuncR type=\"table\"", html, StringComparison.Ordinal);
        Assert.Contains("filter=\"url(#t1_", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OverprintAndKnockoutAreReported()
    {
        string form = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /K true >> /Resources << >>", "1 0 0 rg 20 20 100 100 re f");
        RawPdf.Fixed(RawPdf.Build("/G1 gs 0 1 0 rg 10 10 100 100 re f /G2 gs /Fm1 Do", "/ExtGState << /G1 << /op true /OP true >> /G2 << /ca 0.5 >> >> /XObject << /Fm1 5 0 R >>", 200, 200, form), out IReadOnlyList<PdfHtmlDiagnostic> diagnostics);
        Assert.Contains(diagnostics, static d => d.Code == "overprint");
        Assert.Contains(diagnostics, static d => d.Code == "knockout-group");
    }

    [Fact]
    public void OutputHasNoScriptAndIsStable()
    {
        byte[] pdf = RawPdf.Build("1 0 0 rg 10 10 50 50 re f", string.Empty);
        string a = RawPdf.Fixed(pdf);
        string b = RawPdf.Fixed(pdf);
        Assert.Equal(a, b);
        Assert.DoesNotContain("<script", a, StringComparison.OrdinalIgnoreCase);
    }

    private static int CountOf(string text, string what)
    {
        int n = 0;
        for (int i = text.IndexOf(what, StringComparison.Ordinal); i >= 0; i = text.IndexOf(what, i + what.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }
}
