using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>Writes page-model nodes into the DOM. Every string comes from the model and goes in as text or an attribute value, so the serialiser escapes it.</summary>
internal static class SemanticRenderer
{
    internal static void Render(HtmlBuilder b, MutableNode parent, IReadOnlyList<SNode> nodes)
    {
        // An explicit stack: the model can be as deep as a structure tree, which the file decides.
        var stack = new Stack<(SNode Node, MutableNode Parent)>();
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            stack.Push((nodes[i], parent));
        }

        while (stack.Count > 0)
        {
            (SNode n, MutableNode host) = stack.Pop();
            MutableNode el = host;
            // A paragraph cannot hold blocks (the parser would close it early), so a tree that nests a figure or a section in a paragraph gets the
            // paragraph's text in a paragraph and the blocks after it, in the paragraph's own parent.
            bool splitOut = n.Tag == "p" && HoldsBlocks(n);
            if (n.Tag.Length > 0 && !(splitOut && n.Runs is not { Count: > 0 }))
            {
                el = b.Add(host, n.Tag);
                if (n.Attrs is not null)
                {
                    foreach ((string name, string value) in n.Attrs)
                    {
                        el.SetAttribute(name, value);
                    }
                }
            }

            if (n.Runs is not null)
            {
                Runs(b, el, n.Runs);
            }

            for (int i = n.Kids.Count - 1; i >= 0; i--)
            {
                stack.Push((n.Kids[i], splitOut ? host : el));
            }
        }
    }

    /// <summary>True when a paragraph node holds block-level children.</summary>
    private static bool HoldsBlocks(SNode n)
    {
        foreach (SNode k in n.Kids)
        {
            if (k.Tag is "div" or "section" or "figure" or "table" or "ul" or "ol" or "aside" or "blockquote" or "pre" or "p" or "dl" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            {
                return true;
            }
        }

        return false;
    }

    private static void Runs(HtmlBuilder b, MutableNode parent, List<SRun> runs)
    {
        MutableNode anchor = default;
        string? href = null;
        foreach (SRun r in runs)
        {
            if (r.Text.Length == 0 && r.NoteTarget is null && r.Inline is null)
            {
                continue;
            }

            bool spaceDone = false;
            if (r.Href != href || r.Href is null)
            {
                anchor = default;
                href = r.Href;
            }

            if (r.Href is not null && anchor.IsNull)
            {
                // The separating space belongs outside the anchor, so the link text is its words only.
                if (r.SpaceBefore)
                {
                    b.AddText(parent, " ");
                }

                spaceDone = true;
                anchor = b.Add(parent, "a", ("href", r.Href), ("rel", "noopener noreferrer"));
            }

            MutableNode target = anchor.IsNull ? parent : anchor;
            if (r.SpaceBefore && !spaceDone)
            {
                b.AddText(target, " ");
            }

            MutableNode node = target;
            if (r.Face is not null)
            {
                node = b.Add(node, "span", ("class", r.Face));
            }
            else if (r.Family is "serif" or "sans")
            {
                node = b.Add(node, "span", ("class", "ff-" + r.Family));
            }

            if (r.Lang is not null)
            {
                node = b.Add(node, "span", ("lang", r.Lang));
            }

            if (r.NoteTarget is not null && r.NoteSourceId is not null)
            {
                node = b.Add(node, "sup");
                node = b.Add(node, "a", ("href", "#" + r.NoteTarget), ("id", r.NoteSourceId), ("role", "doc-noteref"));
            }
            else
            {
                switch (r.Kind)
                {
                    case RunKind.Superscript:
                        node = b.Add(node, "sup");
                        break;
                    case RunKind.Subscript:
                        node = b.Add(node, "sub");
                        break;
                    case RunKind.Code:
                        node = b.Add(node, "code");
                        break;
                }
            }

            if (r.Bold)
            {
                node = b.Add(node, "strong");
            }

            if (r.Italic)
            {
                node = b.Add(node, "em");
            }

            if (r.Inline is { } pic)
            {
                b.Add(node, "img", ("src", pic.Get("src") ?? string.Empty), ("alt", pic.Get("alt") ?? string.Empty));
            }
            else if (r.Text.Length > 0)
            {
                b.AddText(node, r.Text);
            }
        }
    }
}
