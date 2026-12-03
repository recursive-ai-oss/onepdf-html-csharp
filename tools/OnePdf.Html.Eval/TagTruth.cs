using OnePdf;

namespace OnePdf.Html.Eval;

/// <summary>Reads a tagged PDF's structure tree into the shared tree, so the tags can serve as the truth.</summary>
internal static class TagTruth
{
    private const int MaxDepth = 200;

    internal static Node? FromPdf(string path)
    {
        using PdfDocument doc = PdfDocument.Open(path);
        PdfStructureTree? tree = doc.StructureTree;
        if (tree is null)
        {
            return null;
        }

        var root = new Node("Div");
        foreach (PdfStructureItem item in tree.Children)
        {
            Convert(doc, item, root, 0);
        }

        return root;
    }

    private static void Convert(PdfDocument doc, PdfStructureItem item, Node into, int depth)
    {
        if (depth > MaxDepth)
        {
            return;
        }

        switch (item)
        {
            case PdfStructureNode node:
                Node? mapped = Map(node);
                if (mapped is null)
                {
                    return;
                }

                if (mapped.Role == "Link")
                {
                    // The target the link's annotation carries (a /URI action), so links are compared by where they go, as the HTML's are.
                    foreach (PdfStructureItem k in node.Children)
                    {
                        if (k is PdfObjectReference { IsAnnotation: true, Target: PdfDictionary annot }
                            && annot.GetDictionary("A")?.GetString("URI")?.GetText() is { Length: > 0 } uri
                            && (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)))
                        {
                            mapped.Attrs["href"] = uri;
                            break;
                        }
                    }
                }

                bool hasElementKids = node.Children.Any(c => c is PdfStructureNode);
                bool hasDirectContent = node.Children.Any(c => c is PdfMarkedContentReference);
                if (!hasElementKids)
                {
                    string text = node.GetText();
                    if (text.Length > 0)
                    {
                        mapped.Add(Node.TextLeaf(text));
                    }
                }
                else
                {
                    // Content mixed with child elements (a paragraph holding a link): the node keeps its whole text, the
                    // children are still read for their own structure.
                    if (hasDirectContent)
                    {
                        mapped.Text = node.GetText();
                    }

                    foreach (PdfStructureItem k in node.Children)
                    {
                        if (k is PdfStructureNode)
                        {
                            Convert(doc, k, mapped, depth + 1);
                        }
                    }
                }

                into.Add(mapped);
                break;
        }
    }

    // ISO 32000-2 14.8.5.4.3 (ListNumbering): Decimal and the Roman and alphabetic styles number items; None, Disc, Circle and Square do not.
    private static bool IsOrdered(string value) =>
        value.Contains("Decimal", StringComparison.OrdinalIgnoreCase) || value.Contains("Roman", StringComparison.OrdinalIgnoreCase) || value.Contains("Alpha", StringComparison.OrdinalIgnoreCase);

    private static Node? Map(PdfStructureNode n)
    {
        string type = n.StandardType ?? n.Type;
        Node node;
        switch (type)
        {
            case "H" or "H1":
                node = new Node("H1");
                break;
            case "H2" or "H3" or "H4" or "H5" or "H6":
                node = new Node(type);
                break;
            case "P" or "BlockQuote" or "Code" or "Quote":
                node = new Node("P");
                break;
            case "L":
                node = new Node("L");
                node.Attrs["ordered"] = n.ListNumbering is { } ln && IsOrdered(ln.ToString()) ? "true" : "false";
                break;
            case "LI":
                node = new Node("LI");
                break;
            case "Lbl":
                node = new Node("Lbl");
                break;
            case "Table":
                node = new Node("Table");
                break;
            case "TR":
                node = new Node("TR");
                break;
            case "TH" or "TD":
                node = new Node(type);
                if (n.ColSpan is { } cs and > 1)
                {
                    node.Attrs["colSpan"] = cs.ToString(CultureInfo.InvariantCulture);
                }

                if (n.RowSpan is { } rs and > 1)
                {
                    node.Attrs["rowSpan"] = rs.ToString(CultureInfo.InvariantCulture);
                }

                break;
            case "Caption":
                node = new Node("Caption");
                break;
            case "Figure":
                node = new Node("Figure");
                node.Attrs["alt"] = n.Alt ?? "";
                break;
            case "Link":
                node = new Node("Link");
                break;
            case "Note" or "FENote":
                node = new Node("Note");
                break;
            case "Artifact":
                return null;
            case "Span" or "Reference" or "Em" or "Strong" or "Sub":
                node = new Node("Span");
                break;
            default:
                node = new Node("Div");
                break;
        }

        return node;
    }
}
