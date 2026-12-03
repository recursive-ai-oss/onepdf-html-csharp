using System.Globalization;
using System.Text;

namespace OnePdf.Html;

/// <summary>
/// The web fonts of one reflowed page: for each PDF font the page shows, a WOFF2 subset whose characters (the Unicode text the extraction reads from the
/// glyphs) lead to the glyph shapes the PDF draws. The text in the HTML stays the extracted Unicode text, so it selects, searches and reads aloud as text; only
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

    private sealed class Face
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
    }

    /// <summary>Builds the faces of a page, or null when the page shows no text a face can carry. Fonts are written in order of first use, so the output is the same on every run.</summary>
    internal static SemanticFaces? Build(EmitContext c)
    {
        PdfHtmlPageAnalysis a = c.Analysis;
        TextCapture cap = TextCapture.Run(a.DisplayList);
        var faces = new Dictionary<string, Face>(StringComparer.Ordinal);
        var order = new List<string>();
        HashSet<int> annotationRuns = [.. cap.Runs.Where(static r => r.Annotation).Select(static r => r.Index)];
        foreach (CapturedGlyph g in cap.Glyphs)
        {
            if (annotationRuns.Contains(g.Run) || g.Shape is null || string.IsNullOrEmpty(g.Unicode))
            {
                continue;
            }

            PageFont pf = cap.Fonts[g.Font];
            string name = Untag(pf.BaseFont ?? pf.Name);
            if (!faces.TryGetValue(name, out Face? f))
            {
                faces[name] = f = new Face();
                order.Add(name);
            }

            if (g.Unicode == " ")
            {
                if (f.SpaceAdvance < 0)
                {
                    f.SpaceAdvance = g.Shape.Advance;
                }

                continue;
            }

            if (g.Shape.Blank || f.Shapes.Count >= PageFont.MaxShapes)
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

        if (order.Count == 0)
        {
            return null;
        }

        var result = new SemanticFaces();
        var css = new StringBuilder();
        string prefix = "s" + (a.PageIndex + 1).ToString(CultureInfo.InvariantCulture) + "f";
        int n = 0;
        foreach (string name in order)
        {
            Face f = faces[name];
            if (f.Singles.Count + f.Sequences.Count == 0)
            {
                continue;
            }

            if (!f.Singles.ContainsKey(' '))
            {
                var space = new GlyphShape(0, -1, null, f.SpaceAdvance >= 0 ? f.SpaceAdvance : 250, true);
                f.Singles[' '] = space;
                f.Use(space);
            }

            byte[]? woff2 = FixedTextPage.BuildFont(f.Shapes, f.Singles, f.Sequences.Values);
            if (woff2 is null)
            {
                continue;
            }

            string? url = c.Assets.Add("font/woff2", "woff2", woff2);
            if (url is null)
            {
                c.Report(PdfSeverity.Warning, "asset-limit", "a web font was left out: the page has reached the asset limit");
                break;
            }

            string family = prefix + n.ToString(CultureInfo.InvariantCulture);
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
}
