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
        node.Kind == RecursiveAI.OneHtml.NodeKind.DocumentFragment ? _doc.SerializeChildren(node) : _doc.SerializeNode(node);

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
