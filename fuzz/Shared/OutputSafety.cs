using System.Globalization;
using System.Text;
using RecursiveAI.OneHtml;

namespace OnePdf.Html.Safety;

/// <summary>
/// Checks that HTML produced by the converter is safe to open in a browser. One implementation serves the tests, the fuzz targets and
/// the corpus sweep, so all three judge output by the same rules.
/// </summary>
/// <remarks>
/// The rules, applied to the parsed document the way a browser would read it (character references decoded, tags nested as the parser
/// nests them):
/// <list type="bullet">
/// <item>no script-capable element: <c>script</c>, <c>iframe</c>, <c>frame</c>, <c>frameset</c>, <c>object</c>, <c>embed</c>, <c>applet</c>, <c>base</c>,
/// <c>template</c>, a refreshing <c>meta</c>, SVG <c>foreignObject</c>, <c>set</c> and <c>animate*</c>;</item>
/// <item>no event-handler attribute (<c>on…</c>), no <c>srcdoc</c>;</item>
/// <item>a link target (<c>a</c>, <c>area</c>) is a fragment, a relative reference, or <c>http</c>, <c>https</c> or <c>mailto</c>: never
/// <c>javascript:</c>, <c>data:</c>, <c>file:</c>, <c>vbscript:</c> or any other scheme;</item>
/// <item>a resource reference (<c>src</c>, <c>srcset</c>, <c>poster</c>, <c>link href</c>, SVG <c>href</c>, CSS <c>url()</c>) stays inside the document:
/// a fragment, a relative path or a <c>data:</c> image or font, never an absolute or protocol-relative web address;</item>
/// <item>no CSS <c>@import</c>, <c>expression()</c>, <c>behavior</c> or <c>-moz-binding</c> in a style element or attribute;</item>
/// <item>well-formed: the parser records no error;</item>
/// <item>only with <see cref="OutputChecks.Characters"/>: the text holds no unpaired surrogate, no noncharacter and no control character other than
/// tab, line feed, form feed and carriage return. These are parse errors that browsers repair (a control character is dropped or shown as
/// U+FFFD), so they are reported separately from the safety rules.</item>
/// </list>
/// </remarks>
internal static class OutputSafety
{
    private static readonly HashSet<string> BannedElements = new(StringComparer.Ordinal)
    {
        "script", "iframe", "frame", "frameset", "object", "embed", "applet", "base", "template", "foreignobject", "set", "animate", "animatetransform", "animatemotion", "handler", "listener",
    };

    private static readonly HashSet<string> ResourceAttributes = new(StringComparer.Ordinal)
    {
        "src", "srcset", "poster", "data", "background", "longdesc", "manifest", "codebase", "icon", "lowsrc", "dynsrc",
    };

    private static readonly HashSet<string> AlwaysBannedAttributes = new(StringComparer.Ordinal) { "srcdoc", "formaction", "action", "ping", "ev:event" };

    /// <summary>Returns the violations in <paramref name="html"/> under the given rules; an empty list means the output passes.</summary>
    public static List<string> Check(string html, int maxReported = 20, OutputChecks checks = OutputChecks.Output)
    {
        var found = new List<string>();
        void Add(string message)
        {
            if (found.Count < maxReported)
            {
                found.Add(message.Length <= 240 ? message : message[..237] + "...");
            }
        }

        if ((checks & OutputChecks.Characters) != 0)
        {
            CheckCharacters(html, Add);
        }

        Document doc;
        try
        {
            doc = Document.Parse(html, new ParseOptions { RecordErrors = true });
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Add("the HTML could not be parsed: " + e.GetType().Name + ": " + e.Message);
            return found;
        }

        foreach (var error in doc.ParseErrors)
        {
            string text = error.ToString();
            bool character = text.Contains("ControlCharacter", StringComparison.Ordinal) || text.Contains("Noncharacter", StringComparison.Ordinal)
                || text.Contains("NullCharacter", StringComparison.Ordinal);
            if ((checks & OutputChecks.WellFormed) == 0 || (character && (checks & OutputChecks.Characters) == 0))
            {
                continue;
            }

            Add("parse error: " + text);
            if (found.Count >= maxReported)
            {
                break;
            }
        }

        foreach (Node n in doc.Root.Descendants)
        {
            if (!n.IsElement)
            {
                continue;
            }

            CheckElement(n, checks, Add);
        }

        return found;
    }

    private static void CheckCharacters(string html, Action<string> add)
    {
        for (int i = 0; i < html.Length; i++)
        {
            char c = html[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= html.Length || !char.IsLowSurrogate(html[i + 1]))
                {
                    add("unpaired high surrogate at " + i);
                    return;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c))
            {
                add("unpaired low surrogate at " + i);
                return;
            }
            else if (c < ' ' && c is not ('\t' or '\n' or '\f' or '\r'))
            {
                add("control character U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture) + " at " + i);
                return;
            }
            else if (c is '\uFFFE' or '\uFFFF')
            {
                add("noncharacter at " + i);
                return;
            }
        }
    }

    private static void CheckElement(Node n, OutputChecks checks, Action<string> add)
    {
        bool urls = (checks & OutputChecks.Urls) != 0;
        bool css = (checks & OutputChecks.Css) != 0;
        string tag = n.LocalName.ToLowerInvariant();
        if (BannedElements.Contains(tag))
        {
            add("forbidden element <" + tag + ">");
        }

        if (tag == "meta" && n.GetAttribute("http-equiv") is { } equiv && equiv.Trim().Equals("refresh", StringComparison.OrdinalIgnoreCase))
        {
            add("meta refresh");
        }

        if (tag == "style" && css)
        {
            CheckCss(n.TextContent ?? string.Empty, "style element", add);
        }

        bool isLinkElement = tag is "a" or "area";
        foreach (Attr a in n.Attributes)
        {
            string name = a.QualifiedName.ToLowerInvariant();
            string value = a.Value.ToString();
            if (name.StartsWith("on", StringComparison.Ordinal))
            {
                add("event-handler attribute " + name + " on <" + tag + ">");
            }
            else if (AlwaysBannedAttributes.Contains(name))
            {
                add("forbidden attribute " + name + " on <" + tag + ">");
            }
            else if (name == "style")
            {
                if (css)
                {
                    CheckCss(value, "style attribute on <" + tag + ">", add);
                }
            }
            else if (!urls)
            {
                // The remaining rules are about where references point.
            }
            else if (name is "href" or "xlink:href")
            {
                if (isLinkElement)
                {
                    CheckLinkTarget(value, tag, add);
                }
                else
                {
                    CheckResource(value, name + " on <" + tag + ">", add);
                }
            }
            else if (ResourceAttributes.Contains(name))
            {
                if (name == "srcset")
                {
                    foreach (string candidate in SplitSrcset(value))
                    {
                        CheckResource(candidate, "srcset on <" + tag + ">", add);
                    }
                }
                else
                {
                    CheckResource(value, name + " on <" + tag + ">", add);
                }
            }
        }
    }

    private static IEnumerable<string> SplitSrcset(string value)
    {
        // A candidate is a URL followed by an optional descriptor; data URLs hold commas, so split on a comma that follows whitespace or ends a descriptor.
        foreach (string part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int space = part.IndexOfAny([' ', '\t', '\n']);
            yield return space < 0 ? part : part[..space];
        }
    }

    /// <summary>The scheme of a URL as a browser reads it (tabs, newlines and leading blanks ignored), lower-cased, or null for a relative reference.</summary>
    internal static string? SchemeOf(string url)
    {
        var sb = new StringBuilder(url.Length);
        foreach (char c in url)
        {
            if (c is '\t' or '\n' or '\r')
            {
                continue;
            }

            sb.Append(c);
        }

        string s = sb.ToString().TrimStart(' ', '\f', '\u0001', '\u0002', '\u0003', '\u0004', '\u0005', '\u0006', '\u0007', '\b', '\v', '\u000e', '\u000f', '\u0010', '\u0011', '\u0012', '\u0013', '\u0014', '\u0015', '\u0016', '\u0017', '\u0018', '\u0019', '\u001a', '\u001b', '\u001c', '\u001d', '\u001e', '\u001f');
        if (s.Length == 0 || !char.IsAsciiLetter(s[0]))
        {
            return null;
        }

        for (int i = 1; i < s.Length; i++)
        {
            char c = s[i];
            if (c == ':')
            {
                return s[..i].ToLowerInvariant();
            }

            if (!(char.IsAsciiLetterOrDigit(c) || c is '+' or '-' or '.'))
            {
                return null;
            }
        }

        return null;
    }

    private static string StripBlanks(string url) => url.TrimStart(' ', '\t', '\n', '\r', '\f');

    private static void CheckLinkTarget(string url, string tag, Action<string> add)
    {
        string t = StripBlanks(url);
        if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("\\\\", StringComparison.Ordinal))
        {
            // A protocol-relative link is a web link on the page's own scheme; the converter only writes absolute http, https and mailto.
            add("protocol-relative link target on <" + tag + ">: " + t);
            return;
        }

        string? scheme = SchemeOf(t);
        if (scheme is not null && scheme is not ("http" or "https" or "mailto"))
        {
            add("link target with scheme '" + scheme + "' on <" + tag + ">: " + t);
        }
    }

    private static void CheckResource(string url, string where, Action<string> add)
    {
        string t = StripBlanks(url);
        if (t.Length == 0)
        {
            return;
        }

        if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("\\\\", StringComparison.Ordinal))
        {
            add("protocol-relative resource in " + where + ": " + t);
            return;
        }

        string? scheme = SchemeOf(t);
        if (scheme is null)
        {
            return;
        }

        if (scheme == "data")
        {
            string rest = t[(t.IndexOf(':') + 1)..].TrimStart().ToLowerInvariant();
            if (rest.StartsWith("image/", StringComparison.Ordinal) || rest.StartsWith("font/", StringComparison.Ordinal)
                || rest.StartsWith("application/font", StringComparison.Ordinal) || rest.StartsWith("application/x-font", StringComparison.Ordinal)
                || rest.StartsWith("application/vnd.ms-fontobject", StringComparison.Ordinal) || rest.StartsWith("application/octet-stream", StringComparison.Ordinal))
            {
                return;
            }

            add("data URL that is not an image or font in " + where + ": " + t);
            return;
        }

        add("resource with scheme '" + scheme + "' in " + where + ": " + t);
    }

    private static string UnescapeCss(string css)
    {
        if (css.IndexOf('\\', StringComparison.Ordinal) < 0)
        {
            return css;
        }

        var sb = new StringBuilder(css.Length);
        for (int i = 0; i < css.Length; i++)
        {
            char c = css[i];
            if (c != '\\' || i + 1 >= css.Length)
            {
                sb.Append(c);
                continue;
            }

            int j = i + 1;
            int value = 0;
            int digits = 0;
            while (j < css.Length && digits < 6 && char.IsAsciiHexDigit(css[j]))
            {
                value = (value * 16) + Convert.ToInt32(css[j].ToString(), 16);
                j++;
                digits++;
            }

            if (digits > 0)
            {
                if (value is 0 or > 0x10FFFF or (>= 0xD800 and <= 0xDFFF))
                {
                    value = 0xFFFD;
                }

                sb.Append(char.ConvertFromUtf32(value));
                if (j < css.Length && css[j] is ' ' or '\t' or '\n' or '\r' or '\f')
                {
                    j++;
                }

                i = j - 1;
            }
            else
            {
                sb.Append(css[j]);
                i = j;
            }
        }

        return sb.ToString();
    }

    private static void CheckCss(string cssText, string where, Action<string> add)
    {
        string css = UnescapeCss(cssText);
        // Comments are skipped by browsers; a comment inside a keyword splits nothing, so drop them before looking.
        var sb = new StringBuilder(css.Length);
        for (int i = 0; i < css.Length; i++)
        {
            if (css[i] == '/' && i + 1 < css.Length && css[i + 1] == '*')
            {
                int end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    break;
                }

                i = end + 1;
                continue;
            }

            sb.Append(css[i]);
        }

        css = sb.ToString();
        string lower = css.ToLowerInvariant();
        if (lower.Contains("@import", StringComparison.Ordinal))
        {
            add("CSS @import in " + where);
        }

        foreach (string bad in new[] { "expression(", "-moz-binding", "behavior:", "behaviour:", "javascript:", "vbscript:" })
        {
            if (lower.Contains(bad, StringComparison.Ordinal))
            {
                add("CSS '" + bad + "' in " + where);
            }
        }

        int at = 0;
        while ((at = lower.IndexOf("url(", at, StringComparison.Ordinal)) >= 0)
        {
            int start = at + 4;
            while (start < css.Length && css[start] is ' ' or '\t' or '\n' or '\r' or '\f')
            {
                start++;
            }

            string arg;
            if (start < css.Length && css[start] is '"' or '\'')
            {
                char q = css[start];
                int end = css.IndexOf(q, start + 1);
                arg = end < 0 ? css[(start + 1)..] : css[(start + 1)..end];
                at = end < 0 ? css.Length : end;
            }
            else
            {
                int end = css.IndexOf(')', start);
                arg = end < 0 ? css[start..] : css[start..end];
                at = end < 0 ? css.Length : end;
            }

            CheckResource(arg.Trim(), "CSS url() in " + where, add);
        }
    }
}

/// <summary>Which groups of rules <see cref="OutputSafety.Check"/> applies.</summary>
[Flags]
internal enum OutputChecks
{
    /// <summary>Script-capable elements, event-handler attributes and <c>srcdoc</c>.</summary>
    Markup = 1,

    /// <summary>Link targets and resource references.</summary>
    Urls = 2,

    /// <summary>CSS in style elements and attributes.</summary>
    Css = 4,

    /// <summary>The parser records no error other than those about characters.</summary>
    WellFormed = 8,

    /// <summary>Control characters, noncharacters and unpaired surrogates in the text.</summary>
    Characters = 16,

    /// <summary>What the converters' output must satisfy.</summary>
    Output = Markup | Urls | Css | WellFormed,

    /// <summary>The output rules plus the character rules.</summary>
    Strict = Output | Characters,
}
