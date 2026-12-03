using System.Globalization;
using System.Text;
using OneImage;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// What the vector, image and fallback parts of one page share: the id and class counters, the definitions (clip paths, gradients, patterns,
/// masks) that go into the page's definition block, the style classes, the images already written, and the picture the raster fallback crops.
/// </summary>
internal sealed class FixedPageState
{
    private readonly Dictionary<string, string> _defs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _classes = new(StringComparer.Ordinal);
    private int _ids;
    private Image? _raster;
    private bool _rasterTried;

    internal FixedPageState(EmitContext emit, double pxPerPt)
    {
        Emit = emit;
        PxPerPt = pxPerPt;
        WidthPx = emit.Analysis.Width * pxPerPt;
        HeightPx = emit.Analysis.Height * pxPerPt;
        PageNumber = emit.Analysis.PageIndex + 1;
    }

    internal EmitContext Emit { get; }

    internal double PxPerPt { get; }

    internal double WidthPx { get; }

    internal double HeightPx { get; }

    internal int PageNumber { get; }

    /// <summary>Markup for the page's definition block.</summary>
    internal StringBuilder Defs { get; } = new();

    /// <summary>The page's style rules.</summary>
    internal StringBuilder Css { get; } = new();

    /// <summary>Images written for this page, by the object and the colour they were made for.</summary>
    internal Dictionary<(object, string), (string? Url, int Width, int Height, string? Key)> Images { get; } = [];

    /// <summary>Whether the page's note that a shading pattern's graphics state is not applied has been reported.</summary>
    internal bool PatternStateNoted { get; set; }

    /// <summary>Elements drawn from the page picture, by reason.</summary>
    internal SortedDictionary<string, int> Fallbacks { get; } = new(StringComparer.Ordinal);

    internal int Elements { get; set; }

    /// <summary>Gradients and patterns written for this page, by the object and the transform they were written for.</summary>
    internal Dictionary<(object, string), string> ObjectDefs { get; } = [];

    /// <summary>A piece of the page picture as a PNG file, or null at the asset limit.</summary>
    internal string? RasterPiece(Image raster, int x, int y, int w, int h)
    {
        Image piece = raster.Crop(x, y, w, h);
        using var ms = new MemoryStream();
        // The picture is opaque (the page on white paper): a large piece is a smooth area such as a gradient or a photograph, which JPEG stores in a fraction of the size.
        bool jpeg = (long)w * h >= 40_000;
        if (jpeg)
        {
            piece.Save(ms, JpegFormat.Instance, new SaveOptions { EncoderOptions = new JpegEncoderOptions { Quality = 88 } }, Emit.CancellationToken);
        }
        else
        {
            piece.Save(ms, PngFormat.Instance, cancellationToken: Emit.CancellationToken);
        }

        byte[] data = ms.ToArray();
        string key = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(data).AsSpan(0, 9)).Replace('+', '-').Replace('/', '_');
        return Emit.Assets.Add(jpeg ? "image/jpeg" : "image/png", jpeg ? "jpg" : "png", data, key);
    }

    /// <summary>A new id, unique in the document: page number and a counter.</summary>
    internal string NewId(char kind) => kind.ToString() + PageNumber.ToString(CultureInfo.InvariantCulture) + "_" + (++_ids).ToString(CultureInfo.InvariantCulture);

    /// <summary>The id of the definition made for <paramref name="key"/>, if there is one.</summary>
    internal bool TryGetDef(string key, out string id) => _defs.TryGetValue(key, out id!);

    internal void AddDef(string key, string id) => _defs[key] = id;

    /// <summary>The class for a declaration list; the rule is written once.</summary>
    internal string StyleClass(string declarations)
    {
        if (!_classes.TryGetValue(declarations, out string? name))
        {
            name = "q" + PageNumber.ToString(CultureInfo.InvariantCulture) + "_" + _classes.Count.ToString("x", CultureInfo.InvariantCulture);
            _classes[declarations] = name;
            Css.Append('.').Append(name).Append('{').Append(declarations).Append('}');
        }

        return name;
    }

    internal void CountFallback(string reason)
    {
        Fallbacks.TryGetValue(reason, out int n);
        Fallbacks[reason] = n + 1;
    }

    /// <summary>The page drawn by the bridge at the fallback resolution, or null when it could not be drawn. Drawn once per page.</summary>
    internal Image? GetRaster(out double dpi)
    {
        PdfHtmlPageAnalysis a = Emit.Analysis;
        dpi = PageRasterizer.FitDpi(Emit.Options.RasterDpi, a.Width, a.Height, Emit.Options.MaxRasterPixels);
        if (!_rasterTried)
        {
            _rasterTried = true;
            if (dpi < Emit.Options.RasterDpi)
            {
                Emit.Report(PdfSeverity.Info, "raster-reduced", $"the page picture was drawn at {CssFormat.Num(dpi)} dpi instead of {CssFormat.Num(Emit.Options.RasterDpi)} to stay within {Emit.Options.MaxRasterPixels} pixels");
            }

            try
            {
                _raster = Emit.Document.RenderPage(a.PageIndex, dpi, Emit.CancellationToken);
            }
            catch (ImageException ex)
            {
                Emit.Report(PdfSeverity.Error, "raster-failed", "the page picture could not be drawn: " + ex.Message);
            }
        }

        return _raster;
    }

    internal void ReportFallbacks()
    {
        foreach (KeyValuePair<string, int> kv in Fallbacks)
        {
            Emit.Report(PdfSeverity.Info, "raster-fallback", $"{kv.Value} element(s) were drawn from the page picture: {kv.Key}");
        }
    }
}
