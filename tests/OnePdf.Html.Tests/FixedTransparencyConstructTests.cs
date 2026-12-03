namespace OnePdf.Html.Tests;

/// <summary>
/// Constructs a browser can't composite, in fixed layout: knockout groups, overprint, a soft mask's backdrop colour and the graphics state of a
/// shading pattern. Each is either written as markup that matches the reference render, or drawn from the page picture for that element only,
/// and the diagnostics say which.
/// </summary>
public class FixedTransparencyConstructTests
{
    private const string Group = "/Type /XObject /Subtype /Form /BBox [0 0 200 200]";

    private static string Fixed(string content, string resources, out IReadOnlyList<PdfHtmlDiagnostic> diagnostics, params string[] objects) =>
        RawPdf.Fixed(RawPdf.Build(content, resources, 200, 200, objects), out diagnostics);

    private static bool Fell(IReadOnlyList<PdfHtmlDiagnostic> d, string reason) =>
        d.Any(x => x.Code == "raster-fallback" && x.Message.Contains(reason, StringComparison.Ordinal));

    [Fact]
    public void KnockoutGroupWithTransparentContentIsCutFromThePagePicture()
    {
        string form = RawPdf.Stream($"{Group} /Group << /S /Transparency /K true >> /Resources << /ExtGState << /G << /ca 0.5 >> >> >>", "/G gs 1 0 0 rg 20 20 100 100 re f 0 0 1 rg 60 60 100 100 re f");
        string html = Fixed("/F Do", "/XObject << /F 5 0 R >>", out IReadOnlyList<PdfHtmlDiagnostic> d, form);
        Assert.True(Fell(d, "knockout group"), string.Join("; ", d));
        Assert.Contains("<image href=", html, StringComparison.Ordinal);
        Assert.DoesNotContain(d, static x => x.Code == "knockout-group");
    }

    [Fact]
    public void KnockoutGroupWithOpaqueContentStaysMarkup()
    {
        // Knocking out only matters where elements are not opaque.
        string form = RawPdf.Stream($"{Group} /Group << /S /Transparency /K true >> /Resources << >>", "1 0 0 rg 20 20 100 100 re f 0 0 1 rg 60 60 100 100 re f");
        string html = Fixed("/G gs /F Do", "/ExtGState << /G << /ca 0.5 >> >> /XObject << /F 5 0 R >>", out IReadOnlyList<PdfHtmlDiagnostic> d, form);
        Assert.DoesNotContain(d, static x => x.Code is "raster-fallback" or "knockout-group");
        Assert.DoesNotContain("<image", html, StringComparison.Ordinal);
        Assert.Contains("opacity=\".5\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void KnockoutGroupUnderAnAlphaFrameIsOrdinaryAndReported()
    {
        // The page picture already holds the outer alpha; cutting from it inside the frame would apply it twice.
        string form = RawPdf.Stream($"{Group} /Group << /S /Transparency /K true >> /Resources << /ExtGState << /G << /ca 0.5 >> >> >>", "/G gs 1 0 0 rg 20 20 100 100 re f 0 0 1 rg 60 60 100 100 re f");
        string outer = RawPdf.Stream($"{Group} /Group << /S /Transparency /I true >> /Resources << /XObject << /K 5 0 R >> >>", "/K Do");
        string html = Fixed("/A gs /O Do", "/ExtGState << /A << /ca 0.6 >> >> /XObject << /O 6 0 R >>", out IReadOnlyList<PdfHtmlDiagnostic> d, form, outer);
        Assert.Contains(d, static x => x.Code == "knockout-group");
        Assert.False(Fell(d, "knockout group"));
        Assert.DoesNotContain("<image", html, StringComparison.Ordinal);
    }

    [Fact]
    public void OverprintIsNotSimulatedAndSaysSo()
    {
        string html = Fixed("1 0 0 0 k 20 20 100 100 re f /G gs 0 1 0 0 k 60 60 100 100 re f", "/ExtGState << /G << /op true /OP true /OPM 1 >> >>", out IReadOnlyList<PdfHtmlDiagnostic> d);
        Assert.Contains(d, static x => x.Code == "overprint" && x.Message.Contains("reference render", StringComparison.Ordinal));
        Assert.DoesNotContain(d, static x => x.Code == "raster-fallback");
        Assert.DoesNotContain("<image", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/BC [1]", "fill=\"#fff\"")]
    [InlineData("/BC [0.5]", "fill=\"#808080\"")]
    [InlineData("/BC [1 0 0]", "fill=\"#f00\"")]
    public void SoftMaskBackdropColourIsPaintedUnderTheMaskContent(string bc, string expected)
    {
        string mask = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [50 50 150 150] /Group << /S /Transparency /CS /DeviceGray >> /Resources << >>", "1 g 70 70 60 60 re f");
        string html = Fixed("/G gs 1 0 0 rg 0 0 200 200 re f", $"/ExtGState << /G << /SMask << /Type /Mask /S /Luminosity /G 5 0 R {bc} >> >> >>", out IReadOnlyList<PdfHtmlDiagnostic> d, mask);
        int m = html.IndexOf("<mask id=", StringComparison.Ordinal);
        Assert.True(m >= 0);
        int end = html.IndexOf("</mask>", m, StringComparison.Ordinal);
        string maskMarkup = html[m..end];
        Assert.Contains("<rect x=\"0\" y=\"0\"", maskMarkup, StringComparison.Ordinal);
        Assert.Contains(expected, maskMarkup, StringComparison.Ordinal);
        Assert.DoesNotContain(d, static x => x.Code == "raster-fallback");
    }

    [Fact]
    public void SoftMaskWithoutBackdropOrTransferHasNoExtraRectangle()
    {
        string mask = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [50 50 150 150] /Group << /S /Transparency /CS /DeviceGray >> /Resources << >>", "1 g 70 70 60 60 re f");
        string html = Fixed("/G gs 1 0 0 rg 0 0 200 200 re f", "/ExtGState << /G << /SMask << /Type /Mask /S /Luminosity /G 5 0 R >> >> >>", out _, mask);
        int m = html.IndexOf("<mask id=", StringComparison.Ordinal);
        Assert.DoesNotContain("<rect x=\"0\" y=\"0\"", html[m..html.IndexOf("</mask>", m, StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void TransferFunctionAlsoAppliesWhereTheMaskPaintsNothing()
    {
        // Inverting transfer: outside the painted square the mask value is 0, which becomes 1.
        string mask = RawPdf.Stream("/Type /XObject /Subtype /Form /BBox [0 0 200 200] /Group << /S /Transparency /CS /DeviceGray >> /Resources << >>", "1 g 70 70 60 60 re f");
        string html = Fixed("/G gs 1 0 0 rg 0 0 200 200 re f", "/ExtGState << /G << /SMask << /Type /Mask /S /Luminosity /G 5 0 R /TR << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >> >> >> >>", out _, mask);
        int m = html.IndexOf("<mask id=", StringComparison.Ordinal);
        string maskMarkup = html[m..html.IndexOf("</mask>", m, StringComparison.Ordinal)];
        int filter = maskMarkup.IndexOf("<g filter=", StringComparison.Ordinal);
        int rect = maskMarkup.IndexOf("<rect x=\"0\" y=\"0\"", StringComparison.Ordinal);
        Assert.True(filter >= 0 && rect > filter, "the backdrop rectangle must sit inside the filtered group");
    }

    [Fact]
    public void ShadingPatternGraphicsStateIsNotAppliedAndSaysSo()
    {
        const string pattern = "<< /PatternType 2 /ExtGState << /ca 0.5 >> /Shading << /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 200 0] /Extend [true true] /Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> >> >>";
        string html = Fixed("/Pattern cs /P scn 20 20 100 100 re f", "/Pattern << /P 5 0 R >>", out IReadOnlyList<PdfHtmlDiagnostic> d, pattern);
        Assert.Contains(d, static x => x.Code == "pattern-extgstate");
        Assert.Contains("<linearGradient", html, StringComparison.Ordinal);
        Assert.DoesNotContain(d, static x => x.Code == "raster-fallback");
    }
}
