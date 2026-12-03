using System.Text;
using RecursiveAI.OneHtml;

namespace OnePdf.Html.Render;

/// <summary>
/// Header and footer templates that hold more than text. A template is parsed and written out again, so what reaches the document is
/// markup this class produced: scripts, event handlers and comments are dropped and every text and attribute value is escaped.
/// Placeholder elements become empty spans that CSS fills with the page counters, or spans holding the value.
/// </summary>
internal static class TemplateMarkup
{
    private const int MaxNodes = 5000;
    private static readonly System.Buffers.SearchValues<char> BadNameChars = System.Buffers.SearchValues.Create("\"'<> =/");

    // Elements that run code, embed another document or reach for a resource. The renderer runs no script, so this is defence in depth: whatever
    // a template holds, what is written out carries none of them. SVG names are compared without regard to case (foreignObject).
    private static bool IsDropped(string tag) =>
        tag.ToLowerInvariant() is "script" or "style" or "template" or "iframe" or "frame" or "frameset" or "object" or "embed" or "applet" or "link" or "meta" or "base"
            or "foreignobject" or "set" or "animate" or "animatetransform" or "animatemotion";

    private static bool IsVoid(string tag) =>
        tag is "area" or "base" or "br" or "col" or "embed" or "hr" or "img" or "input" or "link" or "meta" or "source" or "track" or "wbr";

    private static bool IsPlainTag(string tag) =>
        tag is "br" or "p" or "div" or "span" or "b" or "i" or "u" or "em" or "strong" or "small" or "sub" or "sup";

    /// <summary>
    /// True when a template holds more than text and placeholders: an element of another kind (an image, a table, a link), or a plain one
    /// with its own <c>class</c>, <c>style</c> or <c>id</c>. Such a template is drawn as HTML; the rest stay CSS text.
    /// </summary>
    public static bool IsRich(string template)
    {
        Document doc = Document.Parse(template);
        Node body = doc.DocumentElement.IsNull ? default : doc.DocumentElement.QuerySelector("body");
        if (body.IsNull)
        {
            return false;
        }

        foreach (Node n in body.Descendants)
        {
            if (n.Kind != NodeKind.Element || PageCss.Placeholder(n) is not null)
            {
                continue;
            }

            if (!IsPlainTag(n.LocalName) || n.HasAttribute("style") || n.HasAttribute("class") || n.HasAttribute("id"))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The wrapper element the converter puts at the start of the body for one template.</summary>
    public static string Wrap(string slot, string template, string? title, string? url, string? date)
    {
        var sb = new StringBuilder("<div data-onepdf-hf=\"").Append(slot).Append("\">");
        Write(sb, template, title, url, date);
        return sb.Append("</div>").ToString();
    }

    private static void Write(StringBuilder sb, string template, string? title, string? url, string? date)
    {
        Document doc = Document.Parse(template);
        Node body = doc.DocumentElement.IsNull ? default : doc.DocumentElement.QuerySelector("body");
        if (body.IsNull)
        {
            return;
        }

        int nodes = 0;
        Node n = body.FirstChild;
        while (!n.IsNull)
        {
            if (++nodes > MaxNodes)
            {
                return;
            }

            bool descend = false;
            if (n.Kind == NodeKind.Element)
            {
                string tag = n.LocalName;
                string? placeholder = PageCss.Placeholder(n);
                if (placeholder is not null)
                {
                    sb.Append("<span class=\"").Append(placeholder).Append("\">");
                    switch (placeholder)
                    {
                        case "title":
                            Escape(sb, title, false);
                            break;
                        case "url":
                            Escape(sb, url, false);
                            break;
                        case "date":
                            Escape(sb, date, false);
                            break;
                    }

                    sb.Append("</span>");
                }
                else if (!IsDropped(tag))
                {
                    sb.Append('<').Append(tag);
                    foreach (Attr a in n.Attributes)
                    {
                        string an = a.QualifiedName;
                        if (an.Length == 0 || an.StartsWith("on", StringComparison.OrdinalIgnoreCase) || an.Equals("srcdoc", StringComparison.OrdinalIgnoreCase)
                            || an.AsSpan().IndexOfAny(BadNameChars) >= 0)
                        {
                            continue;
                        }

                        sb.Append(' ').Append(an).Append("=\"");
                        Escape(sb, a.Value.ToString(), true);
                        sb.Append('"');
                    }

                    sb.Append('>');
                    if (!IsVoid(tag) && !n.FirstChild.IsNull)
                    {
                        n = n.FirstChild;
                        descend = true;
                    }
                    else if (!IsVoid(tag))
                    {
                        sb.Append("</").Append(tag).Append('>');
                    }
                }
            }
            else if (n.Kind == NodeKind.Text)
            {
                Escape(sb, n.Data.ToString(), false);
            }

            if (descend)
            {
                continue;
            }

            // Next sibling, or up and close each parent until a sibling is found or the template ends.
            while (true)
            {
                Node next = n.NextSibling;
                if (!next.IsNull)
                {
                    n = next;
                    break;
                }

                n = n.Parent;
                if (n.Index == body.Index)
                {
                    return;
                }

                sb.Append("</").Append(n.LocalName).Append('>');
            }
        }
    }

    private static void Escape(StringBuilder sb, string? text, bool attribute)
    {
        if (text is null)
        {
            return;
        }

        foreach (char c in text)
        {
            switch (c)
            {
                case '&':
                    sb.Append("&amp;");
                    break;
                case '<':
                    sb.Append("&lt;");
                    break;
                case '>':
                    sb.Append("&gt;");
                    break;
                case '"' when attribute:
                    sb.Append("&quot;");
                    break;
                default:
                    sb.Append(c);
                    break;
            }
        }
    }
}
