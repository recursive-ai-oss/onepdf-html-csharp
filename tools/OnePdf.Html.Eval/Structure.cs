using System.Text.Json;
using System.Text.Json.Nodes;

namespace OnePdf.Html.Eval;

/// <summary>
/// A document tree in one vocabulary, shared by the truth (a PDF structure tree or a document built in code) and by the HTML
/// under test (its DOM mapped by <see cref="HtmlMap"/>). Roles: <c>Div</c> (transparent block), <c>Span</c> (transparent inline),
/// <c>H1</c>..<c>H6</c>, <c>P</c>, <c>L</c> (attribute <c>ordered</c>), <c>LI</c>, <c>Lbl</c>, <c>Table</c>, <c>TR</c>, <c>TH</c>,
/// <c>TD</c> (<c>colSpan</c>, <c>rowSpan</c>), <c>Caption</c>, <c>Figure</c> (<c>alt</c>), <c>Link</c> (<c>href</c>), <c>Note</c>,
/// <c>Artifact</c> and the text leaf <c>#text</c>.
/// </summary>
internal sealed class Node(string role)
{
    internal string Role { get; set; } = role;

    internal Dictionary<string, string> Attrs { get; } = [];

    internal List<Node> Kids { get; } = [];

    internal string Text { get; set; } = "";

    internal string? Attr(string key) => Attrs.TryGetValue(key, out string? v) ? v : null;

    internal static Node TextLeaf(string text) => new("#text") { Text = text };

    internal Node Add(Node kid)
    {
        Kids.Add(kid);
        return kid;
    }

    internal JsonObject ToJson()
    {
        var o = new JsonObject { ["role"] = Role };
        if (Role == "#text")
        {
            o["text"] = Text;
            return o;
        }

        if (Attrs.Count > 0)
        {
            var a = new JsonObject();
            foreach (KeyValuePair<string, string> kv in Attrs.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                a[kv.Key] = kv.Value;
            }

            o["attrs"] = a;
        }

        if (Kids.Count > 0)
        {
            var k = new JsonArray();
            foreach (Node n in Kids)
            {
                k.Add(n.ToJson());
            }

            o["children"] = k;
        }

        return o;
    }

    internal static Node FromJson(JsonNode j)
    {
        string role = j["role"]!.GetValue<string>();
        var n = new Node(role);
        if (role == "#text")
        {
            n.Text = j["text"]?.GetValue<string>() ?? "";
            return n;
        }

        if (j["attrs"] is JsonObject a)
        {
            foreach (KeyValuePair<string, JsonNode?> kv in a)
            {
                n.Attrs[kv.Key] = kv.Value?.GetValue<string>() ?? "";
            }
        }

        if (j["children"] is JsonArray ks)
        {
            foreach (JsonNode? k in ks)
            {
                n.Kids.Add(FromJson(k!));
            }
        }

        return n;
    }

    internal static Node LoadTruth(string path)
    {
        JsonNode doc = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { MaxDepth = 2000 })!;
        return FromJson(doc["root"]!);
    }
}

/// <summary>One thing a document says structurally: a heading, a list item, a table cell, a figure, a link and so on.</summary>
internal sealed record Item(string Kind, string Attrs, string Text);

/// <summary>The structure items of a tree and the text of its nodes. The same code reads the truth and the HTML, so a rule cannot favour either.</summary>
internal static class Structure
{
    private static bool IsInline(string role) => role is "Span" or "Link" or "#text";

    /// <summary>
    /// The visible text of a node in reading order. Labels (list markers) and artifacts are not content. A block boundary is
    /// a space, so tokens never run together; inline nodes join without one, as a browser's text would.
    /// </summary>
    internal static string Text(Node n, bool excludeLists = false)
    {
        var sb = new StringBuilder();
        Append(n, sb, excludeLists);
        return Normalize(sb.ToString());
    }

    private static void Append(Node n, StringBuilder sb, bool excludeLists)
    {
        if (n.Role is "Artifact" or "Lbl" || (excludeLists && n.Role == "L"))
        {
            return;
        }

        if (n.Role == "#text")
        {
            sb.Append(n.Text);
            return;
        }

        bool block = !IsInline(n.Role);
        if (block)
        {
            sb.Append(' ');
        }

        if (n.Text.Length > 0)
        {
            // A node that carries its whole text (tags mixing content and child elements) stands for its children's text too.
            sb.Append(n.Text);
            if (block)
            {
                sb.Append(' ');
            }

            return;
        }

        foreach (Node k in n.Kids)
        {
            Append(k, sb, excludeLists);
        }

        if (block)
        {
            sb.Append(' ');
        }
    }

    internal static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (char ch in s)
        {
            if (ch == '\u00AD' || ch == '\u200B' || ch == '\uFEFF')
            {
                continue;
            }

            if (char.IsWhiteSpace(ch) || ch == '\u00A0')
            {
                space = sb.Length > 0;
                continue;
            }

            if (space)
            {
                sb.Append(' ');
                space = false;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    /// <summary>
    /// Joins what producers and converters cut into pieces without meaning to: sibling captions with nothing between them are one caption (a
    /// producer tags each line of a caption), and sibling links with nothing between them and the same target, or none, are one link (a
    /// producer tags each fragment of an address). Both trees go through this, so no converter is favoured.
    /// </summary>
    internal static void Coalesce(Node root)
    {
        var stack = new Stack<Node>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            Node n = stack.Pop();
            for (int i = 0; i + 1 < n.Kids.Count;)
            {
                Node a = n.Kids[i];
                Node b = n.Kids[i + 1];
                bool same = a.Role == b.Role && (a.Role == "Caption" || a.Role == "Link" && (a.Attr("href") ?? "") == (b.Attr("href") ?? ""));
                if (same && a.Text.Length == 0 && b.Text.Length == 0)
                {
                    if (a.Role == "Caption")
                    {
                        a.Add(Node.TextLeaf(" "));
                    }

                    foreach (Node k in b.Kids)
                    {
                        a.Add(k);
                    }

                    n.Kids.RemoveAt(i + 1);
                    continue;
                }

                i++;
            }

            foreach (Node k in n.Kids)
            {
                stack.Push(k);
            }
        }
    }

    internal static List<Item> Items(Node root)
    {
        var o = new List<Item>();
        Walk(root, 0, false, o);
        return o;
    }

    // An element with no text at all (an empty paragraph the producer left behind) says nothing, so it is not an item on either side.
    private static void AddText(List<Item> o, string kind, string attrs, string text)
    {
        if (text.Length > 0)
        {
            o.Add(new Item(kind, attrs, text));
        }
    }

    private static void WalkKids(Node n, int listDepth, bool suppress, List<Item> o)
    {
        foreach (Node k in n.Kids)
        {
            Walk(k, listDepth, suppress, o);
        }
    }

    private static void Walk(Node n, int listDepth, bool suppress, List<Item> o)
    {
        switch (n.Role)
        {
            case "Artifact" or "Lbl" or "#text":
                return;
            case "H1" or "H2" or "H3" or "H4" or "H5" or "H6":
                AddText(o, "Heading", "level=" + n.Role[1], Text(n));
                WalkKids(n, listDepth, true, o);
                return;
            case "P":
                if (!suppress)
                {
                    AddText(o, "Paragraph", "", Text(n));
                }

                WalkKids(n, listDepth, true, o);
                return;
            case "L":
                o.Add(new Item("List", $"ordered={n.Attr("ordered") ?? "false"};depth={listDepth}", ""));
                WalkKids(n, listDepth + 1, suppress, o);
                return;
            case "LI":
                AddText(o, "ListItem", $"depth={Math.Max(0, listDepth - 1)}", Text(n, excludeLists: true));
                WalkKids(n, listDepth, true, o);
                return;
            case "Table":
                WalkTable(n, listDepth, o);
                return;
            case "Figure":
                o.Add(new Item("Figure", "", Normalize(n.Attr("alt") ?? "")));
                WalkKids(n, listDepth, true, o);
                return;
            case "Caption":
                AddText(o, "Caption", "", Text(n));
                return;
            case "Link":
                AddText(o, "Link", n.Attr("href") is { } h ? "href=" + h : "", Text(n));
                return;
            case "Note":
                AddText(o, "Note", "", Text(n));
                WalkKids(n, listDepth, true, o);
                return;
            default:
                WalkKids(n, listDepth, suppress, o);
                return;
        }
    }

    private static void WalkTable(Node table, int listDepth, List<Item> o)
    {
        var rows = new List<Node>();
        var captions = new List<Node>();
        var stack = new Stack<Node>();
        for (int i = table.Kids.Count - 1; i >= 0; i--)
        {
            stack.Push(table.Kids[i]);
        }

        while (stack.Count > 0)
        {
            Node n = stack.Pop();
            if (n.Role == "TR")
            {
                rows.Add(n);
            }
            else if (n.Role == "Caption")
            {
                captions.Add(n);
            }
            else if (n.Role is "Div" or "Span")
            {
                for (int i = n.Kids.Count - 1; i >= 0; i--)
                {
                    stack.Push(n.Kids[i]);
                }
            }
        }

        var occupied = new HashSet<(int, int)>();
        var cells = new List<Item>();
        var cellNodes = new List<Node>();
        int cols = 0;
        for (int r = 0; r < rows.Count; r++)
        {
            int c = 0;
            foreach (Node cell in rows[r].Kids.Where(k => k.Role is "TH" or "TD"))
            {
                while (occupied.Contains((r, c)))
                {
                    c++;
                }

                int cs = Span(cell, "colSpan"), rs = Span(cell, "rowSpan");
                for (int dr = 0; dr < rs && dr < 1000; dr++)
                {
                    for (int dc = 0; dc < cs && dc < 1000; dc++)
                    {
                        occupied.Add((r + dr, c + dc));
                    }
                }

                cells.Add(new Item("Cell", $"row={r};col={c};colSpan={cs};rowSpan={rs};header={(cell.Role == "TH" ? "true" : "false")}", Text(cell)));
                cellNodes.Add(cell);
                c += cs;
                cols = Math.Max(cols, c);
            }
        }

        o.Add(new Item("Table", $"rows={rows.Count};cols={cols}", ""));
        foreach (Node cap in captions)
        {
            o.Add(new Item("Caption", "", Text(cap)));
        }

        for (int i = 0; i < cells.Count; i++)
        {
            o.Add(cells[i]);
            WalkKids(cellNodes[i], listDepth, true, o);
        }
    }

    private static int Span(Node cell, string key) => int.TryParse(cell.Attr(key), NumberStyles.None, CultureInfo.InvariantCulture, out int v) && v > 0 ? v : 1;
}

/// <summary>Found text items the truth does not cover, with their characters and the characters of all found text items.</summary>
internal readonly record struct Uncovered(int Items, long Chars, long TotalChars);

/// <summary>Counts of truth items, found items and matches for one kind.</summary>
internal readonly record struct Tally(long Truth, long Found, long Matched)
{
    public static Tally operator +(Tally a, Tally b) => new(a.Truth + b.Truth, a.Found + b.Found, a.Matched + b.Matched);

    /// <summary>The F1 score: twice the matches over truth plus found. Nothing expected and nothing found scores 1.</summary>
    internal double F1 => Truth + Found == 0 ? 1 : 2.0 * Matched / (Truth + Found);
}

internal static class StructureScore
{
    /// <summary>The pseudo-kind that reports alt-text agreement of figures when figures are scored by presence; never part of an overall.</summary>
    internal const string AltKind = "Figure alt";

    internal static readonly string[] Kinds = ["Heading", "Paragraph", "List", "ListItem", "Table", "Cell", "Figure", "Caption", "Link", "Note"];

    /// <summary>
    /// Scores found items against truth items, per kind. Within a kind the two sequences are aligned in document order (a longest
    /// common subsequence), and an item matches when its attributes are equal (nesting depth, heading level, table position and
    /// spans, header or data) and its text is at least 80 % similar by edit distance; a link whose truth has no target matches any target.
    /// </summary>
    internal static Dictionary<string, Tally> Score(List<Item> truth, List<Item> found, bool figuresByPresence = false) => Score(truth, found, figuresByPresence, out _);

    /// <summary>
    /// As <see cref="Score(List{Item}, List{Item}, bool)"/>, and says how many text items (and characters) of the found side were left out because
    /// the truth does not cover them. A partly tagged page has truth only for what its tags cover; a found heading, paragraph, list item, caption or note
    /// whose text shares fewer than half of its four-character runs with the truth's text is about text the truth is silent on, so it is neither a hit
    /// nor an extra. The same rule applies to every converter. Content and order error still see all of the text.
    /// </summary>
    internal static Dictionary<string, Tally> Score(List<Item> truth, List<Item> found, bool figuresByPresence, out Uncovered uncovered)
    {
        found = DropUncovered(truth, found, out uncovered);
        var result = new Dictionary<string, Tally>();
        if (figuresByPresence)
        {
            // A PDF with its tags removed carries no alt text, so a figure counts when one is found at the same place in
            // document order; whether the alt text agrees is reported apart, over the figures whose truth has alt text.
            Item[] tf = [.. truth.Where(i => i.Kind == "Figure")];
            Item[] ff = [.. found.Where(i => i.Kind == "Figure")];
            int pairs = Math.Min(tf.Length, ff.Length), agree = 0;
            for (int i = 0; i < pairs; i++)
            {
                if (tf[i].Text.Length > 0 && Similar(tf[i].Text, ff[i].Text))
                {
                    agree++;
                }
            }

            result[AltKind] = new Tally(tf.Count(i => i.Text.Length > 0), ff.Count(i => i.Text.Length > 0), agree);
            truth = [.. truth.Select(i => i.Kind == "Figure" ? i with { Text = "" } : i)];
            found = [.. found.Select(i => i.Kind == "Figure" ? i with { Text = "" } : i)];
        }

        foreach (string kind in Kinds)
        {
            Item[] t = [.. truth.Where(i => i.Kind == kind)];
            Item[] f = [.. found.Where(i => i.Kind == kind)];
            result[kind] = new Tally(t.Length, f.Length, t.Length == 0 || f.Length == 0 ? 0 : Lcs(t, f));
        }

        return result;
    }

    private static readonly HashSet<string> TextKinds = ["Heading", "Paragraph", "ListItem", "Caption", "Note"];

    private static List<Item> DropUncovered(List<Item> truth, List<Item> found, out Uncovered uncovered)
    {
        var grams = new HashSet<string>(StringComparer.Ordinal);
        foreach (Item t in truth)
        {
            string q = Squash(t.Text);
            for (int i = 0; i + 4 <= q.Length; i++)
            {
                grams.Add(q.Substring(i, 4));
            }
        }

        var kept = new List<Item>(found.Count);
        int items = 0;
        long chars = 0, all = 0;
        foreach (Item f in found)
        {
            string q = Squash(f.Text);
            if (TextKinds.Contains(f.Kind))
            {
                all += q.Length;
            }

            if (TextKinds.Contains(f.Kind) && q.Length >= 4)
            {
                int hit = 0, n = q.Length - 3;
                for (int i = 0; i < n; i++)
                {
                    if (grams.Contains(q.Substring(i, 4)))
                    {
                        hit++;
                    }
                }

                if (hit * 2 < n)
                {
                    items++;
                    chars += q.Length;
                    continue;
                }
            }

            kept.Add(f);
        }

        uncovered = new Uncovered(items, chars, all);
        return kept;
    }

    private static long Lcs(Item[] t, Item[] f)
    {
        var prev = new int[f.Length + 1];
        var cur = new int[f.Length + 1];
        for (int i = 1; i <= t.Length; i++)
        {
            for (int j = 1; j <= f.Length; j++)
            {
                cur[j] = Matches(t[i - 1], f[j - 1]) ? prev[j - 1] + 1 : Math.Max(prev[j], cur[j - 1]);
            }

            (prev, cur) = (cur, prev);
            Array.Clear(cur);
        }

        return prev[f.Length];
    }

    private static bool Matches(Item t, Item f)
    {
        if (t.Attrs != f.Attrs && !(t.Kind == "Link" && t.Attrs.Length == 0))
        {
            return false;
        }

        return Similar(t.Text, f.Text);
    }

    /// <summary>Text with every white space removed: where a space falls (between CJK words, around punctuation) is not what an item says.</summary>
    private static string Squash(string s) => s.Any(char.IsWhiteSpace) ? string.Concat(s.Where(static c => !char.IsWhiteSpace(c))) : s;

    private static bool Similar(string a, string b)
    {
        a = Squash(a);
        b = Squash(b);
        if (a == b)
        {
            return true;
        }

        int max = Math.Max(a.Length, b.Length);
        int allowed = max / 5;
        if (Math.Abs(a.Length - b.Length) > allowed)
        {
            return false;
        }

        return BoundedDistance(a, b, allowed) <= allowed;
    }

    /// <summary>Levenshtein distance, or any value above the bound once it is certain to exceed it.</summary>
    private static int BoundedDistance(string a, string b, int bound)
    {
        int n = a.Length, m = b.Length;
        var prev = new int[m + 1];
        var cur = new int[m + 1];
        for (int j = 0; j <= m; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= n; i++)
        {
            cur[0] = i;
            int rowMin = i;
            int lo = Math.Max(1, i - bound), hi = Math.Min(m, i + bound);
            if (lo > 1)
            {
                cur[lo - 1] = bound + 1;
            }

            for (int j = lo; j <= hi; j++)
            {
                int v = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                cur[j] = v;
                rowMin = Math.Min(rowMin, v);
            }

            if (hi < m)
            {
                cur[hi + 1] = bound + 1;
            }

            if (rowMin > bound)
            {
                return bound + 1;
            }

            (prev, cur) = (cur, prev);
        }

        return prev[m];
    }
}
