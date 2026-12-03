using System.Globalization;
using System.Text;

namespace OnePdf.Html;

/// <summary>
/// The web fonts of a reflowed document (or of one page converted on its own): for each PDF font the text shows, one WOFF2 subset whose characters (the
/// Unicode text the extraction reads from the glyphs) lead to the glyph shapes the PDF draws. A document gets one subset per font however many pages use
/// it; the first page that shows a character decides the shape it is drawn with. The text in the HTML stays the extracted Unicode text, so it selects, searches and reads aloud as text; only
/// its look is the PDF's. The shapes and the font building are those of the fixed-layout text.
/// </summary>
internal sealed class SemanticFaces
{
    private readonly Dictionary<string, string> _classOf = new(StringComparer.Ordinal);

    private SemanticFaces()
    {
    }

    /// <summary>The style rules of the page's faces: <c>@font-face</c> rules and one class per font.</summary>
    internal string Css { get; private set; } = string.Empty;

    /// <summary>The class that sets text in the face written for the PDF font <paramref name="fontName"/>, or null when none was written.</summary>
    internal string? ClassFor(string? fontName) => fontName is not null && _classOf.TryGetValue(Untag(fontName), out string? c) ? c : null;

    /// <summary>The font name without the six-letter subset tag (<c>ABCDEF+Name</c>), which names a subset rather than a font (ISO 32000-2 9.6.4).</summary>
    private static string Untag(string name) => name.Length > 7 && name[6] == '+' ? name[7..] : name;

    internal sealed class Face
    {
        internal readonly SortedDictionary<int, GlyphShape> Singles = [];
        internal readonly SortedDictionary<string, (int[] Cps, GlyphShape Shape)> Sequences = new(StringComparer.Ordinal);
        internal readonly List<GlyphShape> Shapes = [];
        internal readonly HashSet<GlyphShape> Seen = new(ReferenceEqualityComparer.Instance);
        internal int SpaceAdvance = -1;

        internal void Use(GlyphShape s)
        {
            if (Seen.Add(s))
            {
                Shapes.Add(s);
            }
        }

        internal bool Full => Shapes.Count >= PageFont.MaxShapes;
    }

    /// <summary>The glyphs the text of one or more pages shows, by PDF font, in order of first use. What <c>Build</c> writes fonts from.</summary>
    internal sealed class Usage
    {
        internal readonly Dictionary<string, Face> Faces = new(StringComparer.Ordinal);
        internal readonly List<string> Order = [];

        internal Face FaceOf(string name)
        {
            if (!Faces.TryGetValue(name, out Face? f))
            {
                Faces[name] = f = new Face();
                Order.Add(name);
            }

            return f;
        }
    }

    /// <summary>The most faces one document gets; a file with more distinct fonts than this keeps the first ones' look and sets the rest in the generic family.</summary>
    private const int MaxFaces = 512;

    /// <summary>Reads the glyphs the text of a page's display list shows.</summary>
    internal static Usage Collect(PdfDisplayList list)
    {
        TextCapture cap = TextCapture.Run(list);
        var usage = new Usage();
        HashSet<int> annotationRuns = [.. cap.Runs.Where(static r => r.Annotation).Select(static r => r.Index)];
        foreach (CapturedGlyph g in cap.Glyphs)
        {
            if (annotationRuns.Contains(g.Run) || g.Shape is null || string.IsNullOrEmpty(g.Unicode))
            {
                continue;
            }

            PageFont pf = cap.Fonts[g.Font];
            Face f = usage.FaceOf(Untag(pf.BaseFont ?? pf.Name));
            if (g.Unicode == " ")
            {
                if (f.SpaceAdvance < 0)
                {
                    f.SpaceAdvance = g.Shape.Advance;
                }

                continue;
            }

            if (g.Shape.Blank || f.Full)
            {
                continue;
            }

            int[]? cps = FixedTextPage.Characters(g.Unicode);
            if (cps is null || cps.Length == 0)
            {
                continue;
            }

            // The first glyph a character is shown with wins; a later variant of it (an alternate form) keeps the character's own look.
            if (cps.Length == 1)
            {
                if (f.Singles.TryAdd(cps[0], g.Shape))
                {
                    f.Use(g.Shape);
                }
            }
            else
            {
                string key = string.Join(',', cps);
                if (f.Sequences.TryAdd(key, (cps, g.Shape)))
                {
                    f.Use(g.Shape);
                }
            }
        }

        return usage;
    }

    /// <summary>Adds what a later page shows to <paramref name="into"/>; characters it already has keep their shapes.</summary>
    internal static void Merge(Usage into, Usage from)
    {
        foreach (string name in from.Order)
        {
            Face src = from.Faces[name];
            Face f = into.FaceOf(name);
            if (f.SpaceAdvance < 0)
            {
                f.SpaceAdvance = src.SpaceAdvance;
            }

            foreach (KeyValuePair<int, GlyphShape> kv in src.Singles)
            {
                if (!f.Full && f.Singles.TryAdd(kv.Key, kv.Value))
                {
                    f.Use(kv.Value);
                }
            }

            foreach (KeyValuePair<string, (int[] Cps, GlyphShape Shape)> kv in src.Sequences)
            {
                if (!f.Full && f.Sequences.TryAdd(kv.Key, kv.Value))
                {
                    f.Use(kv.Value.Shape);
                }
            }
        }
    }

    /// <summary>The fonts a page shows on its own, written as assets of that page. Null when the page shows no text a face can carry.</summary>
    internal static SemanticFaces? Build(EmitContext c)
    {
        PdfHtmlPageAnalysis a = c.Analysis;
        Usage usage = Collect(a.DisplayList);
        string prefix = "s" + (a.PageIndex + 1).ToString(CultureInfo.InvariantCulture) + "f";
        bool limit = false;
        SemanticFaces? faces = Build(usage, prefix, c.Document.Notices, data =>
        {
            string? url = c.Assets.Add("font/woff2", "woff2", data);
            limit |= url is null;
            return url;
        });
        if (limit)
        {
            c.Report(PdfSeverity.Warning, "asset-limit", "a web font was left out: the page has reached the asset limit");
        }

        return faces;
    }

    /// <summary>
    /// Builds one font per PDF font in <paramref name="usage"/>, in order of first use, so the output is the same on every run. <paramref name="place"/> stores a
    /// font's bytes and returns the URL the style refers to it by, or null when it cannot be stored (that font and the rest are left out).
    /// </summary>
    internal static SemanticFaces? Build(Usage usage, string familyPrefix, FontNotices? notices, Func<byte[], string?> place)
    {
        if (usage.Order.Count == 0)
        {
            return null;
        }

        var result = new SemanticFaces();
        var css = new StringBuilder();
        int n = 0;
        foreach (string name in usage.Order)
        {
            Face f = usage.Faces[name];
            if (f.Singles.Count + f.Sequences.Count == 0)
            {
                continue;
            }

            if (n >= MaxFaces)
            {
                break;
            }

            if (!f.Singles.ContainsKey(' '))
            {
                var space = new GlyphShape(0, -1, null, f.SpaceAdvance >= 0 ? f.SpaceAdvance : 250, true);
                f.Singles[' '] = space;
                f.Use(space);
            }

            byte[]? woff2 = FixedTextPage.BuildFont(f.Shapes, f.Singles, f.Sequences.Values, notices?.NoticeFor(name));
            if (woff2 is null)
            {
                continue;
            }

            string? url = place(woff2);
            if (url is null)
            {
                break;
            }

            string family = familyPrefix + n.ToString(CultureInfo.InvariantCulture);
            n++;
            string generic = FontStyle.Family(name) switch
            {
                "mono" => "ui-monospace,Menlo,Consolas,monospace",
                "serif" => "Georgia,'Times New Roman',serif",
                _ => "system-ui,Arial,sans-serif",
            };

            // The face already has the weight and slant the PDF draws, so the strong and em elements around its text must not embolden or slant it again;
            // code is kept as an element but set in the same face.
            css.Append("@font-face{font-family:").Append(family).Append(";src:url(\"").Append(url).Append("\") format(\"woff2\")}")
                .Append('.').Append(family).Append("{font-family:").Append(family).Append(',').Append(generic).Append(";font-weight:400;font-style:normal}")
                .Append('.').Append(family).Append(" strong,.").Append(family).Append(" em{font-weight:inherit;font-style:inherit}")
                .Append('.').Append(family).Append(" code{font-family:inherit}");
            result._classOf[name] = family;
        }

        result.Css = css.ToString();
        return result._classOf.Count == 0 ? null : result;
    }

    /// <summary>
    /// The fonts of the selected pages of a document: every page is read once for the glyphs it shows (in windows, in parallel, merged in page order so the
    /// result does not depend on the degree), and each font is built once. Under a sink that keeps assets as files each font is a file named after its
    /// bytes, returned in <paramref name="files"/> for the first page written; otherwise the style carries it as a <c>data:</c> URI.
    /// </summary>
    internal static SemanticFaces? ForDocument(DocumentContext doc, IPdfHtmlSink sink, int degree, List<PdfHtmlAsset> files, CancellationToken ct)
    {
        var all = new Usage();
        IReadOnlyList<int> pages = doc.SelectedPages;
        int window = Math.Max(1, degree * 2);
        for (int start = 0; start < pages.Count; start += window)
        {
            int count = Math.Min(window, pages.Count - start);
            var batch = new Usage?[count];
            if (degree == 1 || count == 1)
            {
                for (int k = 0; k < count; k++)
                {
                    batch[k] = CollectPage(doc, pages[start + k], ct);
                }
            }
            else
            {
                try
                {
                    Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = ct }, k => batch[k] = CollectPage(doc, pages[start + k], ct));
                }
                catch (AggregateException ae) when (ae.InnerExceptions.Count > 0)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ae.InnerExceptions[0]).Throw();
                }
            }

            foreach (Usage? u in batch)
            {
                if (u is not null)
                {
                    Merge(all, u);
                }
            }
        }

        bool inline = sink.AssetMode == PdfHtmlAssetMode.Inline;
        return Build(all, "wf", doc.Notices, data =>
        {
            if (inline)
            {
                return "data:font/woff2;base64," + Convert.ToBase64String(data);
            }

            string path = sink.AssetPathPrefix + "font-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data), 0, 8).ToLowerInvariant() + ".woff2";
            if (!files.Exists(x => x.Path == path))
            {
                files.Add(new PdfHtmlAsset(path, "font/woff2", data));
            }

            return path;
        });
    }

    private static Usage? CollectPage(DocumentContext doc, int pageIndex, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            var list = new PdfDisplayList();
            doc.Document.Pages[pageIndex].Interpret(list, new PdfInterpretOptions(), ct);
            return Collect(list);
        }
        catch (PdfException)
        {
            // The page is reported when it is converted; its text has no web font.
            return null;
        }
    }
}
