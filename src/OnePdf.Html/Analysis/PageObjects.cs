using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>An image drawn on the page, with where it sits in upright page space (points, y up).</summary>
internal sealed class PageImage
{
    internal PageImage(PdfRectangle bounds, PdfImage image, int mcid)
    {
        Bounds = bounds;
        Image = image;
        Mcid = mcid;
    }

    internal PdfRectangle Bounds { get; }

    internal PdfImage Image { get; }

    /// <summary>The marked-content identifier the image was drawn under, or -1.</summary>
    internal int Mcid { get; }
}

/// <summary>A filled-in form field on the page.</summary>
internal sealed class PageField
{
    internal PdfRectangle Bounds;
    internal string Name = string.Empty;
    internal PdfFieldKind Kind;
    internal string? Value;
    internal bool IsChecked;
    internal bool ReadOnly;
    internal bool Multiline;
    internal IReadOnlyList<string> Options = [];
    internal IReadOnlyList<string> Selected = [];
}

/// <summary>A note, comment or markup annotation that carries text.</summary>
internal sealed class PageNote
{
    internal PdfRectangle Bounds;
    internal string Subtype = string.Empty;
    internal string? Author;
    internal string Text = string.Empty;
}

/// <summary>
/// What a page holds besides its text: images, form fields and annotation text, each with its place on the page. The display list is replayed once into a
/// small collecting device, so the page is not interpreted a second time.
/// </summary>
internal sealed class PageObjects
{
    private const int MaxObjects = 4096;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PdfHtmlPageAnalysis, PageObjects> Cache = new();

    internal List<PageImage> Images { get; } = [];

    /// <summary>The area the vector paths of each marked-content id cover (output space), so a figure drawn with paths can be cut from the page picture.</summary>
    internal Dictionary<int, PdfRectangle> PathBounds { get; } = [];

    internal List<PageField> Fields { get; } = [];

    internal List<PageNote> Notes { get; } = [];

    internal static PageObjects For(DocumentContext ctx, PdfHtmlPageAnalysis analysis)
    {
        if (Cache.TryGetValue(analysis, out PageObjects? o))
        {
            return o;
        }

        o = new PageObjects();
        o.CollectImages(analysis);
        o.CollectAnnotations(ctx, analysis);
        Cache.AddOrUpdate(analysis, o);
        return o;
    }

    private void CollectImages(PdfHtmlPageAnalysis a)
    {
        var device = new ImageCollector(a.Height);
        a.DisplayList.Replay(device);
        foreach (KeyValuePair<int, PdfRectangle> kv in device.Paths)
        {
            PathBounds[kv.Key] = kv.Value;
        }

        foreach (PageImage i in device.Images)
        {
            if (Images.Count >= MaxObjects)
            {
                break;
            }

            Images.Add(i);
        }
    }

    private void CollectAnnotations(DocumentContext ctx, PdfHtmlPageAnalysis a)
    {
        foreach (PdfAnnotation an in a.Page.Annotations)
        {
            if (Fields.Count + Notes.Count >= MaxObjects)
            {
                break;
            }

            string type = an.Subtype;
            PdfRectangle bounds = PageGeometry.ToDisplay(a.Page, an.Rect);
            if (type == "Widget")
            {
                PdfFormField? f = ctx.Facts.FieldOf(an.Dictionary);
                if (f is not null && f.Kind != PdfFieldKind.Signature && f.Kind != PdfFieldKind.PushButton)
                {
                    Fields.Add(ToField(f, an, bounds));
                }

                continue;
            }

            if (type is "Link" or "Popup" or "Widget" or "Watermark" or "TrapNet" or "PrinterMark" or "Screen" or "3D" or "Movie" or "Sound" or "RichMedia")
            {
                continue;
            }

            string? text = an.Contents;
            if (string.IsNullOrWhiteSpace(text) || an.Flags.HasFlag(PdfAnnotationOptions.Hidden))
            {
                // Annotations with no text say nothing in reflowing text; hidden ones (flag bit 2) are not shown by viewers either.
                continue;
            }

            Notes.Add(new PageNote { Bounds = bounds, Subtype = type, Author = Clip(an.Title, 200), Text = Clip(text, 20_000)! });
        }
    }

    private static PageField ToField(PdfFormField f, PdfAnnotation an, PdfRectangle bounds)
    {
        string? value = f.IsPassword ? null : f.Value;
        bool on = f.Kind is PdfFieldKind.CheckBox or PdfFieldKind.RadioButton && !string.IsNullOrEmpty(an.Dictionary.GetName("AS")) && an.Dictionary.GetName("AS") != "Off";
        if (f.Kind is PdfFieldKind.CheckBox)
        {
            on = !string.IsNullOrEmpty(f.Value) && f.Value != "Off";
        }

        return new PageField
        {
            Bounds = bounds,
            Name = Clip(f.FullName, 500) ?? string.Empty,
            Kind = f.Kind,
            Value = Clip(value, 20_000),
            IsChecked = on,
            ReadOnly = f.IsReadOnly,
            Multiline = f.IsMultiline,
            Options = [.. f.Options.Take(256).Select(static o => Clip(o.Display ?? o.Export, 500) ?? string.Empty)],
            Selected = [.. f.Values.Take(256).Select(static o => Clip(o, 500) ?? string.Empty)],
        };
    }

    private static string? Clip(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    /// <summary>Records every image the page draws with the area it covers.</summary>
    private sealed class ImageCollector : PdfDevice
    {
        private readonly double _height;
        private readonly List<int> _mcids = [];

        internal ImageCollector(double height) => _height = height;

        internal List<PageImage> Images { get; } = [];

        internal Dictionary<int, PdfRectangle> Paths { get; } = [];

        public override void FillPath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => AddPath(path, state, 0);

        public override void StrokePath(in PdfPath path, in PdfGraphicsState state) => AddPath(path, state, Math.Max(0, state.LineWidth) / 2);

        public override void FillStrokePath(in PdfPath path, bool evenOdd, in PdfGraphicsState state) => AddPath(path, state, Math.Max(0, state.LineWidth) / 2);

        private void AddPath(in PdfPath path, in PdfGraphicsState state, double grow)
        {
            int mcid = CurrentMcid();
            if (mcid < 0 || (!Paths.ContainsKey(mcid) && Paths.Count >= MaxObjects))
            {
                return;
            }

            PdfBounds b = state.Ctm.TransformBounds(path.ControlBounds());
            double x0 = b.Left - grow;
            double x1 = b.Right + grow;
            double y0 = _height - b.Top - grow;
            double y1 = _height - b.Bottom + grow;
            if (!double.IsFinite(x0 + x1 + y0 + y1))
            {
                return;
            }

            if (Paths.TryGetValue(mcid, out PdfRectangle old))
            {
                x0 = Math.Min(x0, old.Left);
                x1 = Math.Max(x1, old.Right);
                y0 = Math.Min(y0, old.Bottom);
                y1 = Math.Max(y1, old.Top);
            }

            Paths[mcid] = new PdfRectangle(x0, y0, x1, y1);
        }

        private int CurrentMcid()
        {
            for (int i = _mcids.Count - 1; i >= 0; i--)
            {
                if (_mcids[i] >= 0)
                {
                    return _mcids[i];
                }
            }

            return -1;
        }

        public override void BeginMarkedContent(string tag, PdfDictionary? properties)
        {
            long id = properties?.GetInt("MCID", -1) ?? -1;
            _mcids.Add(id >= 0 && id <= int.MaxValue ? (int)id : -1);
        }

        public override void EndMarkedContent()
        {
            if (_mcids.Count > 0)
            {
                _mcids.RemoveAt(_mcids.Count - 1);
            }
        }

        public override void DrawImage(in PdfImage image, in PdfGraphicsState state)
        {
            PdfMatrix m = state.Ctm;
            double x0 = double.MaxValue;
            double y0 = double.MaxValue;
            double x1 = double.MinValue;
            double y1 = double.MinValue;
            for (int i = 0; i < 4; i++)
            {
                double u = i & 1;
                double v = i >> 1;
                double x = m.A * u + m.C * v + m.E;
                double y = m.B * u + m.D * v + m.F;
                x0 = Math.Min(x0, x);
                x1 = Math.Max(x1, x);
                y0 = Math.Min(y0, y);
                y1 = Math.Max(y1, y);
            }

            if (!double.IsFinite(x0 + x1 + y0 + y1))
            {
                return;
            }

            int mcid = -1;
            for (int i = _mcids.Count - 1; i >= 0; i--)
            {
                if (_mcids[i] >= 0)
                {
                    mcid = _mcids[i];
                    break;
                }
            }

            // Output space has its origin at the top left with y down; text space has it at the bottom left with y up.
            Images.Add(new PageImage(new PdfRectangle(x0, _height - y1, x1, _height - y0), image, mcid));
        }
    }
}
