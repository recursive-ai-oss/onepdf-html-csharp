using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>
/// Builds HTML through OneHtml's mutable DOM and writes it with the DOM's serialiser, so every text and attribute value that comes from a PDF is escaped by one
/// piece of code. Nothing here ever emits raw markup from the document.
/// </summary>
internal sealed class HtmlBuilder
{
    private readonly MutableDocument _doc;

    internal HtmlBuilder() => _doc = MutableDocument.Parse(string.Empty);

    /// <summary>
    /// A builder whose single values (an attribute such as an inline image, or one paragraph) may be as large as the page's output limit allows;
    /// OneHtml's own default of 1 MiB per value would refuse a picture inlined as a <c>data:</c> URI.
    /// </summary>
    internal HtmlBuilder(PdfHtmlOptions options)
    {
        long value = Math.Min(int.MaxValue / 4, (options.MaxOutputBytesPerPage / 3 * 4) + 4096);
        _doc = MutableDocument.Parse(string.Empty, null, new MutableDocumentOptions { MaxValueLength = (int)value, MaxValueStoreChars = value * 2 });
    }

    internal MutableDocument Document => _doc;

    /// <summary>A detached element with the given attributes (name, value pairs).</summary>
    internal MutableNode Element(string name, params (string Name, string Value)[] attributes)
    {
        MutableNode e = _doc.CreateElement(name);
        foreach ((string n, string v) in attributes)
        {
            e.SetAttribute(n, v);
        }

        return e;
    }

    internal MutableNode Text(string text) => _doc.CreateTextNode(text);

    /// <summary>Appends a new element under <paramref name="parent"/> and returns it.</summary>
    internal MutableNode Add(MutableNode parent, string name, params (string Name, string Value)[] attributes)
    {
        MutableNode e = Element(name, attributes);
        parent.AppendChild(e);
        return e;
    }

    internal void AddText(MutableNode parent, string text) => parent.AppendChild(_doc.CreateTextNode(text));

    /// <summary>The HTML of one node and its descendants.</summary>
    internal string Serialize(MutableNode node) =>
        Clean(node.Kind == RecursiveAI.OneHtml.NodeKind.DocumentFragment ? _doc.SerializeChildren(node) : _doc.SerializeNode(node));

    // Characters the HTML parser reports as errors and browsers drop or replace: C0 controls other than tab, line feed and carriage return, DEL and the
    // C1 controls, noncharacters, and surrogates that are not part of a pair. PDF text can hold any of them (a broken ToUnicode map, a stray control code),
    // and OneHtml's writer, which escapes markup characters only, would pass them through. Every document, page and index leaves through Serialize, so
    // this one place covers all text and attribute values.
    private static readonly System.Buffers.SearchValues<char> Suspect = System.Buffers.SearchValues.Create(SuspectChars());

    private static char[] SuspectChars()
    {
        var chars = new List<char>();
        for (int c = 0; c < 0x20; c++)
        {
            if (c is not (9 or 10 or 13))
            {
                chars.Add((char)c);
            }
        }

        for (int c = 0x7F; c <= 0x9F; c++)
        {
            chars.Add((char)c);
        }

        for (int c = 0xFDD0; c <= 0xFDEF; c++)
        {
            chars.Add((char)c);
        }

        for (int c = 0xD800; c <= 0xDFFF; c++)
        {
            chars.Add((char)c);
        }

        chars.Add('\uFFFE');
        chars.Add('\uFFFF');
        return [.. chars];
    }

    /// <summary>Replaces what the HTML parser would reject (see above) with U+FFFD; returns the same string when there is nothing to replace.</summary>
    internal static string Clean(string html)
    {
        int first = html.AsSpan().IndexOfAny(Suspect);
        if (first < 0)
        {
            return html;
        }

        System.Text.StringBuilder? sb = null;
        int copied = 0;
        for (int i = first; i < html.Length; i++)
        {
            char c = html[i];
            int length = 1;
            bool bad;
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 < html.Length && char.IsLowSurrogate(html[i + 1]))
                {
                    // A pair is fine unless it names the last two code points of a plane.
                    int scalar = char.ConvertToUtf32(c, html[i + 1]);
                    bad = (scalar & 0xFFFE) == 0xFFFE;
                    length = 2;
                }
                else
                {
                    bad = true;
                }
            }
            else
            {
                bad = char.IsLowSurrogate(c) || c < ' ' && c is not ('\t' or '\n' or '\r') || c is >= '\u007F' and <= '\u009F' or >= '\uFDD0' and <= '\uFDEF' or '\uFFFE' or '\uFFFF';
            }

            if (bad)
            {
                sb ??= new System.Text.StringBuilder(html.Length);
                sb.Append(html, copied, i - copied).Append('\uFFFD');
                copied = i + length;
            }

            i += length - 1;
        }

        return sb is null ? html : sb.Append(html, copied, html.Length - copied).ToString();
    }

    /// <summary>The first descendant element with this local name, in document order, or a null node.</summary>
    internal static MutableNode Find(MutableNode root, string localName)
    {
        var stack = new Stack<MutableNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            MutableNode n = stack.Pop();
            if (n.Kind == RecursiveAI.OneHtml.NodeKind.Element && n.LocalName == localName)
            {
                return n;
            }

            var children = new List<MutableNode>();
            foreach (MutableNode c in n.Children)
            {
                children.Add(c);
            }

            for (int i = children.Count - 1; i >= 0; i--)
            {
                stack.Push(children[i]);
            }
        }

        return default;
    }
}
