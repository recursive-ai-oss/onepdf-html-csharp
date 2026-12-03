using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OneImage;
using OneImage.Pdf;

namespace OnePdf.Html.Tests;

/// <summary>
/// Colour in fixed layout: every colour space on a generated page, converted to sRGB the way the reference renderer converts it.
/// The page has one patch per colour; the reference render's centre pixel of each patch is the expected colour.
/// </summary>
public partial class FixedColorTests
{
    private const double PageWidth = 300, PageHeight = 150;
    private const int Columns = 6;

    private static readonly string[] Names =
    [
        "cmyk c", "cmyk m", "cmyk y", "cmyk k", "cmyk mixed", "cmyk white",
        "icc cmyk c", "icc cmyk mixed", "icc rgb p3 red", "icc rgb p3 mixed", "icc gray", "lab 1",
        "lab 2", "calrgb", "calgray", "separation 1", "separation half", "devicen",
        "indexed cmyk 0", "indexed cmyk 1", "gray", "rgb",
    ];

    private static readonly string[] Fills =
    [
        "/DeviceCMYK cs 1 0 0 0 sc", "/DeviceCMYK cs 0 1 0 0 sc", "/DeviceCMYK cs 0 0 1 0 sc", "/DeviceCMYK cs 0 0 0 1 sc", "/DeviceCMYK cs 0.5 0.2 0.8 0.1 sc", "/DeviceCMYK cs 0 0 0 0 sc",
        "/IccCmyk cs 1 0 0 0 sc", "/IccCmyk cs 0.5 0.2 0.8 0.1 sc", "/IccP3 cs 1 0 0 sc", "/IccP3 cs 0.2 0.7 0.3 sc", "/IccGray cs 0.5 sc", "/Lab cs 50 40 -30 sc",
        "/Lab cs 80 -50 50 sc", "/CalRgb cs 0.8 0.3 0.2 sc", "/CalGray cs 0.5 sc", "/Spot cs 1 sc", "/Spot cs 0.5 sc", "/Dn cs 0.7 0.4 sc",
        "/Idx cs 0 sc", "/Idx cs 1 sc", "0.5 g", "0.2 0.6 0.9 rg",
    ];

    private static string Resources() =>
        "/ColorSpace << /IccCmyk [/ICCBased 5 0 R] /IccP3 [/ICCBased 6 0 R] /IccGray [/ICCBased 7 0 R] " +
        "/Lab [/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-128 127 -128 127] >>] " +
        "/CalRgb [/CalRGB << /WhitePoint [0.9505 1 1.089] /Gamma [2.2 2.2 2.2] /Matrix [0.4124 0.2126 0.0193 0.3576 0.7152 0.1192 0.1805 0.0722 0.9505] >>] " +
        "/CalGray [/CalGray << /WhitePoint [0.9505 1 1.089] /Gamma 2.2 >>] " +
        "/Spot [/Separation /Spot /DeviceCMYK << /FunctionType 2 /Domain [0 1] /C0 [0 0 0 0] /C1 [0 1 1 0.1] /N 1 >>] " +
        "/Dn [/DeviceN [/A /B] /DeviceCMYK 8 0 R] " +
        "/Idx [/Indexed /DeviceCMYK 1 <FF000000 00FF8000>] >> " +
        "/XObject << /ImCmyk 9 0 R /ImIcc 10 0 R /ImLab 11 0 R >>";

    private static byte[] Samples4 => [255, 0, 0, 0, 0, 255, 0, 0, 0, 0, 255, 0, 40, 90, 160, 30];

    /// <summary>The generated page: one patch per colour, and three 2 x 2 pictures in other colour spaces on a second page area.</summary>
    internal static byte[] BuildPdf()
    {
        var content = new StringBuilder();
        for (int i = 0; i < Fills.Length; i++)
        {
            (double x, double y) = Patch(i);
            content.Append(CultureInfo.InvariantCulture, $"q {Fills[i]} {x} {y} 40 20 re f Q\n");
        }

        // Three pictures of 2 x 2 large pixels along the bottom.
        content.Append("q 80 0 0 40 10 5 cm /ImCmyk Do Q q 80 0 0 40 110 5 cm /ImIcc Do Q q 80 0 0 40 210 5 cm /ImLab Do Q\n");
        string[] objects =
        [
            RawPdf.Stream("/N 4", Latin1(ColorProfile.GenericCmyk.IccBytes.Span)),
            RawPdf.Stream("/N 3", Latin1(ColorProfile.DisplayP3.IccBytes.Span)),
            RawPdf.Stream("/N 1", Latin1(ColorProfile.Gray.IccBytes.Span)),
            RawPdf.Stream("/FunctionType 4 /Domain [0 1 0 1] /Range [0 1 0 1 0 1 0 1]", "{ 0 0 }"),
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /BitsPerComponent 8 /ColorSpace /DeviceCMYK /Interpolate false", Latin1(Samples4)),
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /BitsPerComponent 8 /ColorSpace [/ICCBased 5 0 R] /Interpolate false", Latin1(Samples4)),
            RawPdf.Stream("/Type /XObject /Subtype /Image /Width 2 /Height 2 /BitsPerComponent 8 /Interpolate false /ColorSpace [/Lab << /WhitePoint [0.9642 1 0.8249] /Range [-128 127 -128 127] >>]",
                Latin1([200, 200, 60, 120, 40, 220, 60, 230, 100, 20, 128, 128])),
        ];
        return RawPdf.Build(content.ToString(), Resources(), PageWidth, PageHeight, objects);
    }

    private static (double X, double Y) Patch(int i) => (5 + (i % Columns * 48), PageHeight - 25 - (i / Columns * 25));

    private static string Latin1(ReadOnlySpan<byte> b) => Encoding.Latin1.GetString(b);

    [GeneratedRegex(@"\.(q\w+)\{fill:(#[0-9a-f]{3,6})\}")]
    private static partial Regex ClassFill();

    [GeneratedRegex(@"<path class=""(q\w+)""")]
    private static partial Regex PathClass();

    private static Rgba32[] Reference(byte[] pdf, out int width, out int height)
    {
        using var ms = new MemoryStream(pdf);
        var load = new LoadOptions { Configuration = new ImageConfiguration().Add(new PdfFormat(new PdfRenderOptions { Dpi = 96 })) };
        Image image = Image.Load(ms, load);
        Image page = image.Frames[0].ToImage();
        width = page.Width;
        height = page.Height;
        return page.ToArray<Rgba32>();
    }

    private static (byte R, byte G, byte B) Hex(string h)
    {
        if (h.Length == 4)
        {
            return ((byte)(Convert.ToInt32(h.Substring(1, 1), 16) * 17), (byte)(Convert.ToInt32(h.Substring(2, 1), 16) * 17), (byte)(Convert.ToInt32(h.Substring(3, 1), 16) * 17));
        }

        return (Convert.ToByte(h.Substring(1, 2), 16), Convert.ToByte(h.Substring(3, 2), 16), Convert.ToByte(h.Substring(5, 2), 16));
    }

    /// <summary>CIE76 colour difference between two sRGB colours (D65).</summary>
    internal static double DeltaE((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        (double l1, double a1, double b1) = Lab(a);
        (double l2, double a2, double b2) = Lab(b);
        return Math.Sqrt(((l1 - l2) * (l1 - l2)) + ((a1 - a2) * (a1 - a2)) + ((b1 - b2) * (b1 - b2)));
    }

    private static (double, double, double) Lab((byte R, byte G, byte B) c)
    {
        static double Lin(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double x = ((0.4124564 * r) + (0.3575761 * g) + (0.1804375 * b)) / 0.95047;
        double y = (0.2126729 * r) + (0.7151522 * g) + (0.0721750 * b);
        double z = ((0.0193339 * r) + (0.1191920 * g) + (0.9503041 * b)) / 1.08883;
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : ((24389.0 / 27 * t) + 16) / 116;
        return ((116 * F(y)) - 16, 500 * (F(x) - F(y)), 200 * (F(y) - F(z)));
    }

    [Fact]
    public void EveryColourSpaceMatchesTheReferenceRender()
    {
        byte[] pdf = BuildPdf();
        Rgba32[] reference = Reference(pdf, out int w, out _);
        string html = RawPdf.Fixed(pdf);
        var byClass = ClassFill().Matches(html).ToDictionary(m => m.Groups[1].Value, m => Hex(m.Groups[2].Value));
        // The patches are the paths, in paint order.
        var fills = PathClass().Matches(html).Select(m => byClass[m.Groups[1].Value]).ToList();
        Assert.Equal(Fills.Length, fills.Count);
        var report = new StringBuilder();
        double worst = 0;
        for (int i = 0; i < Fills.Length; i++)
        {
            (double x, double y) = Patch(i);
            int px = (int)((x + 20) * 96 / 72), py = (int)((PageHeight - (y + 10)) * 96 / 72);
            Rgba32 r = reference[(py * w) + px];
            double de = DeltaE(fills[i], (r.R, r.G, r.B));
            worst = Math.Max(worst, de);
            report.AppendLine(CultureInfo.InvariantCulture, $"{Names[i],-18} html #{fills[i].R:x2}{fills[i].G:x2}{fills[i].B:x2} reference #{r.R:x2}{r.G:x2}{r.B:x2} dE {de:0.0}");
        }

        Assert.True(worst <= 2, report.ToString());
    }

    [Fact]
    public void Cmyk100CyanIsTheProfileColourNotPureCyan()
    {
        (byte r, byte g, byte b) = FixedColors.ToRgb(PdfColorSpace.Cmyk, 1, 0, 0, 0);
        Assert.True(DeltaE((r, g, b), (0x00, 0x9f, 0xe3)) < 6, $"#{r:x2}{g:x2}{b:x2}");
    }

    [Fact]
    public void PicturesInOtherColourSpacesMatchTheReferenceRender()
    {
        byte[] pdf = BuildPdf();
        Rgba32[] reference = Reference(pdf, out int w, out _);
        using var doc = PdfDocument.Open(pdf);
        PdfPage page = doc.Pages[0];
        // The three pictures are drawn at x = 10, 110 and 210, each 80 x 40 pt: four large pixels of 40 x 20 pt.
        double[] left = [10, 110, 210];
        string[] names = ["ImCmyk", "ImIcc", "ImLab"];
        var images = new List<PdfImage>();
        page.Interpret(new CollectImages(images));
        Assert.Equal(3, images.Count);
        for (int k = 0; k < 3; k++)
        {
            PdfImageData d = images[k].GetData(new PdfImageOptions())!;
            var rgb = new byte[4 * 3];
            ColorManagement.ConvertSamples(d.ColorSpace!, d.Samples.Span, 4, rgb);
            for (int q = 0; q < 4; q++)
            {
                double x = left[k] + ((q % 2 * 40) + 20), y = 5 + ((1 - (q / 2)) * 20) + 10;
                int px = (int)(x * 96 / 72), py = (int)((PageHeight - y) * 96 / 72);
                Rgba32 r = reference[(py * w) + px];
                double de = DeltaE((rgb[q * 3], rgb[(q * 3) + 1], rgb[(q * 3) + 2]), (r.R, r.G, r.B));
                Assert.True(de <= 3, $"{names[k]} pixel {q}: ours #{rgb[q * 3]:x2}{rgb[(q * 3) + 1]:x2}{rgb[(q * 3) + 2]:x2} reference #{r.R:x2}{r.G:x2}{r.B:x2} dE {de:0.0}");
            }
        }
    }

    [Fact]
    public void SemanticPicturesAreConvertedToo()
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(BuildPdf(), new PdfHtmlOptions { Mode = PdfHtmlMode.Semantic });
        using var ms = new MemoryStream();
        using (var sink = new PdfHtmlStreamSink(ms))
        {
            c.ConvertTo(sink);
        }

        string html = Encoding.UTF8.GetString(ms.ToArray());
        MatchCollection pictures = Regex.Matches(html, "data:image/png;base64,([A-Za-z0-9+/=]+)");
        Assert.NotEmpty(pictures);
        // One picture is the 2 x 2 CMYK one, whose first pixel is 100 % cyan: the profile's cyan, not pure cyan.
        bool found = false;
        var seen = new StringBuilder();
        foreach (Match m in pictures)
        {
            using var png = new MemoryStream(Convert.FromBase64String(m.Groups[1].Value));
            Rgba32 first = Image.Load(png).ToArray<Rgba32>()[0];
            seen.Append(CultureInfo.InvariantCulture, $"#{first.R:x2}{first.G:x2}{first.B:x2} ");
            found |= DeltaE((first.R, first.G, first.B), (0x00, 0x9f, 0xe3)) < 3;
        }

        Assert.True(found, seen.ToString());
    }

    [Fact]
    public void TheCommittedFileIsWhatTheGeneratorWrites()
    {
        string path = TestData.Of("generated", "colour-spaces.pdf");
        byte[] made = BuildPdf();
        if (Environment.GetEnvironmentVariable("ONEPDF_HTML_WRITE_TESTDATA") == "1")
        {
            File.WriteAllBytes(path, made);
        }

        Assert.Equal(made, File.ReadAllBytes(path));
    }

    private sealed class CollectImages(List<PdfImage> into) : PdfDevice
    {
        public override void DrawImage(in PdfImage image, in PdfGraphicsState state) => into.Add(image);
    }
}
