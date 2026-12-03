using OnePdf.Text;

namespace OnePdf.Html;

/// <summary>A structure element copied out of the file's structure tree, so nothing downstream holds the live tree.</summary>
internal sealed class TagNode
{
    internal string Type = string.Empty;

    /// <summary>The standard type the element stands for after the role map (P, H2, TD, ...), or null when the chain leads nowhere standard.</summary>
    internal string? Standard;

    internal string? Alt;

    internal string? ActualText;

    internal string? Lang;

    internal string? Title;

    internal string? Scope;

    internal string? ListNumbering;

    internal int ColSpan = 1;

    internal int RowSpan = 1;
}

internal enum TagEventKind : byte
{
    Enter,
    Leave,
    Content,
}

/// <summary>One step of a page's walk through the structure tree: an element opens, content of it is on the page, an element closes.</summary>
internal readonly record struct TagEvent(TagEventKind Kind, TagNode Node, int Mcid);

/// <summary>
/// The structure tree of a tagged file cut up by page. For each page it holds the elements that have content there, entered and left in tree order, with
/// the marked-content identifiers of the content in between. An element with content on several pages appears on each, as the same <see cref="TagNode"/>,
/// which is how the pages' pieces are put together again.
/// </summary>
internal sealed class TagIndex
{
    private const int MaxElements = 4_000_000;
    private const int MaxEvents = 16_000_000;

    private readonly Dictionary<int, List<TagEvent>> _pages = [];

    internal bool HasPage(int pageIndex) => _pages.ContainsKey(pageIndex);

    internal IReadOnlyList<TagEvent> Events(int pageIndex) => _pages.TryGetValue(pageIndex, out List<TagEvent>? e) ? e : [];

    /// <summary>The marked-content identifiers the tree gives to a page.</summary>
    internal HashSet<int> Mcids(int pageIndex)
    {
        var set = new HashSet<int>();
        foreach (TagEvent e in Events(pageIndex))
        {
            if (e.Kind == TagEventKind.Content)
            {
                set.Add(e.Mcid);
            }
        }

        return set;
    }

    /// <summary>Reads the tree of a document; null when it has none or none that holds page content.</summary>
    internal static TagIndex? Build(PdfDocument document, CancellationToken cancellationToken)
    {
        PdfStructureTree? tree = document.StructureTree;
        if (tree is null || tree.ElementCount == 0 || tree.ElementCount > MaxElements)
        {
            return null;
        }

        var index = new TagIndex();
        var open = new Dictionary<int, List<TagNode>>();
        long events = 0;

        // The walk is a loop over an explicit stack: the tree's depth comes from the file.
        var path = new List<TagNode>();
        var stack = new Stack<(PdfStructureNode Node, IReadOnlyList<PdfStructureItem> Kids, int Next)>();
        var copies = new Dictionary<PdfStructureNode, TagNode>(ReferenceEqualityComparer.Instance);

        TagNode Copy(PdfStructureNode n)
        {
            if (!copies.TryGetValue(n, out TagNode? t))
            {
                t = new TagNode
                {
                    Type = n.Type,
                    Standard = n.StandardType,
                    Alt = n.Alt,
                    ActualText = n.ActualText,
                    Lang = n.Language,
                    Title = n.Title,
                    Scope = n.Scope?.ToString(),
                    ListNumbering = n.ListNumbering,
                    ColSpan = Math.Clamp(n.ColSpan ?? 1, 1, 1000),
                    RowSpan = Math.Clamp(n.RowSpan ?? 1, 1, 1000),
                };
                copies[n] = t;
            }

            return t;
        }

        void Close(int page)
        {
            if (open.TryGetValue(page, out List<TagNode>? o))
            {
                List<TagEvent> list = index._pages[page];
                for (int j = o.Count - 1; j >= 0; j--)
                {
                    list.Add(new TagEvent(TagEventKind.Leave, o[j], 0));
                }

                o.Clear();
            }
        }

        // Brings a page's open elements to the current path: closes what the path left, opens what it entered.
        void Sync(int page, int depth)
        {
            if (!open.TryGetValue(page, out List<TagNode>? o))
            {
                open[page] = o = [];
                index._pages[page] = [];
            }

            List<TagEvent> list = index._pages[page];
            int k = 0;
            while (k < o.Count && k < depth && ReferenceEquals(o[k], path[k]))
            {
                k++;
            }

            for (int j = o.Count - 1; j >= k; j--)
            {
                list.Add(new TagEvent(TagEventKind.Leave, o[j], 0));
            }

            o.RemoveRange(k, o.Count - k);
            for (int j = k; j < depth; j++)
            {
                list.Add(new TagEvent(TagEventKind.Enter, path[j], 0));
                o.Add(path[j]);
            }
        }

        int lastPage = -1;
        var roots = new List<PdfStructureNode>();
        foreach (PdfStructureItem item in tree.Children)
        {
            if (item is PdfStructureNode rn)
            {
                roots.Add(rn);
            }
        }

        // One walk per root, in order.
        foreach (PdfStructureNode root in roots)
        {
            path.Add(Copy(root));
            stack.Push((root, root.Children, 0));
            while (stack.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (PdfStructureNode node, IReadOnlyList<PdfStructureItem> kids, int next) = stack.Pop();
                if (next >= kids.Count)
                {
                    path.RemoveAt(path.Count - 1);
                    continue;
                }

                stack.Push((node, kids, next + 1));
                PdfStructureItem kid = kids[next];
                if (kid is PdfStructureNode child)
                {
                    path.Add(Copy(child));
                    if (IsEmptyCell(child))
                    {
                        // A cell with nothing in it has no marked content, so it would never be reached from a page. It still holds its place in the row:
                        // dropping it moves every cell after it one column to the left (ISO 32000-2 14.8.4.8.3 gives a cell its column by position).
                        int cellPage = lastPage >= 0 && path.Count >= 2 && open.TryGetValue(lastPage, out List<TagNode>? lo) && lo.Contains(path[^2]) ? lastPage : child.PageIndex >= 0 ? child.PageIndex : lastPage;
                        if (cellPage >= 0 && ++events <= MaxEvents)
                        {
                            Sync(cellPage, path.Count);
                        }

                        path.RemoveAt(path.Count - 1);
                        continue;
                    }

                    stack.Push((child, child.Children, 0));
                    continue;
                }

                if (kid is PdfMarkedContentReference mc)
                {
                    int page = mc.PageIndex >= 0 ? mc.PageIndex : node.PageIndex;
                    if (page < 0 || mc.Mcid < 0 || ++events > MaxEvents)
                    {
                        continue;
                    }

                    Sync(page, path.Count);
                    index._pages[page].Add(new TagEvent(TagEventKind.Content, path[^1], mc.Mcid));
                    lastPage = page;
                }
            }

            path.Clear();
        }

        foreach (int page in open.Keys.ToArray())
        {
            Close(page);
        }

        return index._pages.Count == 0 ? null : index;
    }

    private static bool IsEmptyCell(PdfStructureNode n) => n.StandardType is "TD" or "TH" && n.Children.Count == 0;
}
