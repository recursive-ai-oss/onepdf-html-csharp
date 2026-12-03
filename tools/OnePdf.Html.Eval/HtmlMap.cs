using System.Text.Json.Nodes;

namespace OnePdf.Html.Eval;

/// <summary>
/// Maps a browser DOM (serialised by <see cref="Dom"/>) to the shared tree. This is the contract a semantic converter is judged by:
/// <c>h1</c>-<c>h6</c> (or <c>role=heading</c> with <c>aria-level</c>), <c>p</c>, <c>ul</c>/<c>ol</c> with <c>li</c>, <c>table</c> with
/// <c>tr</c>/<c>th</c>/<c>td</c> (<c>colspan</c>, <c>rowspan</c>) and <c>caption</c>, <c>figure</c> or <c>img</c> (<c>alt</c>) with <c>figcaption</c>,
/// <c>a[href]</c>, and any element with <c>role=doc-footnote</c> or <c>doc-endnote</c> as a note, and `doc-pageheader` or `doc-pagefooter` as an artifact. Everything else is a transparent container.
/// </summary>
internal static class HtmlMap
{
    private static readonly HashSet<string> Inline = new(StringComparer.Ordinal)
    {
        "span", "a", "b", "i", "em", "strong", "u", "s", "sub", "sup", "small", "big", "code", "kbd", "samp", "var", "abbr", "cite", "q", "mark",
        "font", "label", "bdi", "bdo", "ins", "del", "time", "tt", "strike", "wbr", "data", "dfn",
    };

    internal static Node Map(JsonNode dom)
    {
        var root = new Node("Div");
        MapKids(dom, root);
        return root;
    }

    private static void MapKids(JsonNode el, Node into)
    {
        if (el["c"] is not JsonArray kids)
        {
            return;
        }

        foreach (JsonNode? k in kids)
        {
            if (k is JsonValue v && v.TryGetValue(out string? s))
            {
                into.Add(Node.TextLeaf(s));
            }
            else if (k is JsonObject)
            {
                Node? n = MapElement(k, el["t"]?.GetValue<string>());
                if (n is not null)
                {
                    into.Add(n);
                }
            }
        }
    }

    private static string? A(JsonNode el, string name) => el["a"]?[name]?.GetValue<string>();

    private static readonly HashSet<string> TextHosts = ["p", "li", "td", "th", "h1", "h2", "h3", "h4", "h5", "h6", "span", "a", "em", "strong", "b", "i", "sup", "sub", "code", "dt", "dd", "caption", "figcaption"];

    private static Node? MapElement(JsonNode el, string? parentTag = null)
    {
        string tag = el["t"]!.GetValue<string>();
        string? role = A(el, "role");
        if (role is "doc-pageheader" or "doc-pagefooter")
        {
            // Running heads and feet marked by their ARIA role are page furniture, like the tags' artifacts: not content in either tree.
            return new Node("Artifact");
        }

        Node n;
        switch (tag)
        {
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                n = new Node("H" + tag[1]);
                break;
            case "p" or "blockquote" or "pre" or "address":
                n = new Node("P");
                break;
            case "ul" or "ol" or "menu":
                n = new Node("L");
                n.Attrs["ordered"] = tag == "ol" ? "true" : "false";
                break;
            case "li":
                n = new Node("LI");
                break;
            case "table":
                n = new Node("Table");
                break;
            case "tr":
                n = new Node("TR");
                break;
            case "th" or "td":
                n = new Node(tag == "th" ? "TH" : "TD");
                if (A(el, "colspan") is { } cs)
                {
                    n.Attrs["colSpan"] = cs;
                }

                if (A(el, "rowspan") is { } rs)
                {
                    n.Attrs["rowSpan"] = rs;
                }

                break;
            case "caption" or "figcaption":
                n = new Node("Caption");
                break;
            case "figure":
                n = new Node("Figure");
                n.Attrs["alt"] = FirstAlt(el) ?? A(el, "aria-label") ?? "";
                // What a figure holds besides its picture is its text: the caption, and any text the producer kept with it (labels of a chart). It is content in
                // both trees, so it counts in the text metrics wherever it stands.
                foreach (JsonNode? k in el["c"]?.AsArray() ?? [])
                {
                    if (k is JsonValue v && v.TryGetValue(out string? text))
                    {
                        n.Add(Node.TextLeaf(text));
                    }
                    else if (k is JsonObject && k["t"]?.GetValue<string>() != "img")
                    {
                        Node? child = MapElement(k, "figure");
                        if (child is not null)
                        {
                            n.Add(child);
                        }
                    }
                }

                return n;
            case "img":
                if (parentTag is not null && TextHosts.Contains(parentTag))
                {
                    // A picture set in a line of text is part of the line; the tags do not count it as a figure, so neither does the map.
                    return null;
                }

                n = new Node("Figure");
                n.Attrs["alt"] = A(el, "alt") ?? "";
                return n;
            case "svg":
                if (role == "img" || A(el, "aria-label") is not null)
                {
                    n = new Node("Figure");
                    n.Attrs["alt"] = A(el, "aria-label") ?? "";
                    return n;
                }

                return null;
            case "style" or "script":
                // Rules and the like are not content.
                return null;
            case "br":
                return Node.TextLeaf("\n");
            case "a":
                n = new Node(A(el, "href") is null ? "Span" : "Link");
                if (A(el, "href") is { } href)
                {
                    n.Attrs["href"] = href;
                }

                break;
            default:
                n = new Node(Inline.Contains(tag) ? "Span" : "Div");
                break;
        }

        if (role is "doc-footnote" or "doc-endnote")
        {
            n = new Node("Note");
        }
        else if (role == "heading" && int.TryParse(A(el, "aria-level"), NumberStyles.None, CultureInfo.InvariantCulture, out int lvl) && lvl is >= 1 and <= 6)
        {
            n = new Node("H" + lvl);
        }
        else if (A(el, "aria-hidden") == "true")
        {
            return null;
        }

        MapKids(el, n);
        return n;
    }

    private static string? FirstAlt(JsonNode el)
    {
        foreach (JsonNode? k in el["c"]?.AsArray() ?? [])
        {
            if (k is not JsonObject)
            {
                continue;
            }

            if (k["t"]?.GetValue<string>() == "img")
            {
                return A(k, "alt");
            }

            // A figure inside a figure is another figure with its own picture: its alt text is not the outer figure's.
            if (k["t"]?.GetValue<string>() != "figure" && FirstAlt(k) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }
}

/// <summary>Loads an HTML file in Chrome and returns its DOM as JSON for <see cref="HtmlMap"/>.</summary>
internal static class Dom
{
    private const string Script = @"(() => {
  const skip = new Set(['SCRIPT','STYLE','HEAD','NOSCRIPT','TEMPLATE','TITLE']);
  const names = ['href','alt','colspan','rowspan','scope','role','aria-level','aria-label','aria-hidden'];
  function walk(n) {
    if (n.nodeType === 3) return n.nodeValue;
    if (n.nodeType !== 1 || skip.has(n.tagName) || n.hidden) return null;
    const o = { t: n.tagName.toLowerCase() };
    const a = {};
    for (const k of names) { const v = n.getAttribute(k); if (v !== null) a[k] = v; }
    o.a = a;
    o.c = [];
    for (const k of n.childNodes) { const r = walk(k); if (r !== null) o.c.push(r); }
    return o;
  }
  return JSON.stringify(walk(document.body));
})()";

    internal static JsonNode Read(ChromeSession chrome, string html)
    {
        chrome.Open(html);
        return JsonNode.Parse(chrome.Evaluate(Script), documentOptions: new System.Text.Json.JsonDocumentOptions { MaxDepth = 4000 })
            ?? throw new InvalidOperationException("empty DOM");
    }
}
