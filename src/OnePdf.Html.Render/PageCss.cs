using System.Globalization;
using System.Text;
using RecursiveAI.OneHtml;

namespace OnePdf.Html.Render;

/// <summary>
/// Turns the page options and the header and footer templates into one <c>@page</c> block that is appended to the document. CSS Paged Media
/// 3 gives the page-margin boxes, and <c>counter(page)</c> and <c>counter(pages)</c> give the page number and total, so the renderer's
/// own pagination fills them in.
/// </summary>
internal static class PageCss
{
    private static readonly (string Box, int Slot)[] Header = [("@top-left", 0), ("@top-center", 1), ("@top-right", 2)];
    private static readonly (string Box, int Slot)[] Footer = [("@bottom-left", 0), ("@bottom-center", 1), ("@bottom-right", 2)];

    /// <summary>The effective page setup the renderer starts from: what the options say, A4 with 0.5 inch margins otherwise.</summary>
    public static (double W, double H, double Top, double Right, double Bottom, double Left) Setup(HtmlToPdfOptions o)
    {
        HtmlPageSize size = o.PageSize ?? HtmlPageSize.A4;
        if (o.Orientation is { } orientation)
        {
            size = orientation == HtmlPageOrientation.Landscape ? size.Landscape() : size.Portrait();
        }

        HtmlMargins m = o.Margins ?? HtmlMargins.All(48);
        return (size.Width, size.Height, m.Top, m.Right, m.Bottom, m.Left);
    }

    /// <summary>
    /// The CSS to append, or null when the options say nothing the document's own rules do not. A value set in the options is written as a
    /// plain <c>@page</c> rule after the document's style sheets, so it wins over the document's <c>@page</c> rule for the same property.
    /// </summary>
    public static string? Build(HtmlToPdfOptions o, string? title, string? url)
    {
        var sb = new StringBuilder();
        var decl = new StringBuilder();
        (double w, double h, double top, double right, double bottom, double left) = Setup(o);
        if (o.PageSize is not null || o.Orientation is not null)
        {
            decl.Append("size:").Append(Px(w)).Append(' ').Append(Px(h)).Append(';');
        }

        if (o.Margins is not null)
        {
            decl.Append("margin:").Append(Px(top)).Append(' ').Append(Px(right)).Append(' ').Append(Px(bottom)).Append(' ').Append(Px(left)).Append(';');
        }

        AppendBoxes(decl, o.Header, Header, title, url);
        AppendBoxes(decl, o.Footer, Footer, title, url);
        if (decl.Length == 0)
        {
            return null;
        }

        sb.Append("@page{").Append(decl).Append('}');
        return sb.ToString();
    }

    private static void AppendBoxes(StringBuilder css, HtmlHeaderFooter? t, (string Box, int Slot)[] boxes, string? title, string? url)
    {
        if (t is null || t.IsEmpty)
        {
            return;
        }

        string?[] templates = [t.Left, t.Center, t.Right];
        foreach ((string box, int slot) in boxes)
        {
            string? template = templates[slot];
            if (string.IsNullOrWhiteSpace(template))
            {
                continue;
            }

            css.Append(box).Append('{').Append(t.Style.Trim().TrimEnd(';')).Append(";content:").Append(Content(template, title, url)).Append(";}");
        }
    }

    /// <summary>One CSS <c>content</c> value for a template: its text as strings, its placeholders as counters.</summary>
    internal static string Content(string template, string? title, string? url)
    {
        Document doc = Document.Parse(template);
        Node body = doc.DocumentElement.IsNull ? default : doc.DocumentElement.QuerySelector("body");
        var builder = new ContentBuilder();
        if (!body.IsNull)
        {
            foreach (Node n in body.Descendants)
            {
                if (n.Kind == NodeKind.Element)
                {
                    switch (Placeholder(n))
                    {
                        case "pageNumber":
                            builder.Function("counter(page)");
                            break;
                        case "totalPages":
                            builder.Function("counter(pages)");
                            break;
                        case "title":
                            builder.Text(title ?? string.Empty);
                            break;
                        case "url":
                            builder.Text(url ?? string.Empty);
                            break;
                        default:
                            if (n.LocalName is "br" or "p" or "div")
                            {
                                builder.Break();
                            }

                            break;
                    }
                }
                else if (n.Kind == NodeKind.Text && !InsidePlaceholder(n))
                {
                    builder.Text(n.Data.ToString());
                }
            }
        }

        return builder.ToString();
    }

    // Collects a template as CSS content tokens. White space collapses to one space as in HTML, and none is kept at either end.
    private sealed class ContentBuilder
    {
        private readonly StringBuilder _parts = new();
        private readonly StringBuilder _text = new();
        private bool _space;

        public void Text(string value)
        {
            foreach (char c in value)
            {
                if (c is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    _space = true;
                    continue;
                }

                if (_space && (_text.Length > 0 || _parts.Length > 0))
                {
                    _text.Append(' ');
                }

                _space = false;
                _text.Append(c);
            }
        }

        public void Break() => _space = true;

        public void Function(string function)
        {
            if (_space && _text.Length > 0)
            {
                _text.Append(' ');
            }

            Flush();
            if (_parts.Length > 0)
            {
                _parts.Append(' ');
            }

            _parts.Append(function);
            _space = false;
        }

        private void Flush()
        {
            if (_text.Length > 0)
            {
                if (_parts.Length > 0)
                {
                    _parts.Append(' ');
                }

                _parts.Append(Quote(_text.ToString()));
                _text.Clear();
            }
        }

        public override string ToString()
        {
            Flush();
            return _parts.Length == 0 ? "\"\"" : _parts.ToString();
        }
    }

    private static string? Placeholder(Node element)
    {
        string? cls = element.GetAttribute("class");
        if (cls is null)
        {
            return null;
        }

        foreach (string token in cls.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token is "pageNumber" or "totalPages" or "title" or "url")
            {
                return token;
            }
        }

        return null;
    }

    private static bool InsidePlaceholder(Node text)
    {
        for (Node p = text.Parent; !p.IsNull && p.Kind == NodeKind.Element && p.LocalName != "body"; p = p.Parent)
        {
            if (Placeholder(p) is not null)
            {
                return true;
            }
        }

        return false;
    }

    // A CSS string: backslash, quote and newline are escaped, and '<' so a template can never close the <style> element it sits in.
    internal static string Quote(string s)
    {
        var sb = new StringBuilder(s.Length + 2).Append('"');
        foreach (char c in s)
        {
            switch (c)
            {
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '"':
                    sb.Append("\\\"");
                    break;
                case '<':
                    sb.Append("\\3C ");
                    break;
                case '\n':
                case '\r':
                case '\f':
                    sb.Append("\\A ");
                    break;
                default:
                    if (c >= ' ' && c != '\u007f')
                    {
                        sb.Append(c);
                    }

                    break;
            }
        }

        return sb.Append('"').ToString();
    }

    private static string Px(double v) => v.ToString("0.####", CultureInfo.InvariantCulture) + "px";
}
