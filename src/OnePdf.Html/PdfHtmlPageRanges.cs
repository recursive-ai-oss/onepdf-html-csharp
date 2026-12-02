using System.Globalization;

namespace OnePdf.Html;

/// <summary>
/// A set of pages to convert. Text forms are one-based like a print dialog (<c>"1-3,7,10-"</c>); the indices the API returns and takes
/// elsewhere are zero-based like <see cref="PdfDocument.Pages"/>.
/// </summary>
public sealed class PdfHtmlPageRanges
{
    private readonly (int First, int Last)[] _ranges;

    private PdfHtmlPageRanges((int First, int Last)[] ranges) => _ranges = ranges;

    /// <summary>Every page.</summary>
    public static PdfHtmlPageRanges All { get; } = new([(0, int.MaxValue)]);

    /// <summary>
    /// Parses a list of one-based pages and ranges separated by commas: <c>5</c>, <c>2-4</c>, <c>8-</c> (page 8 to the end), <c>-3</c> (the first three).
    /// </summary>
    /// <exception cref="ArgumentException">The text is empty or not a list of pages and ranges, or a page is below 1.</exception>
    public static PdfHtmlPageRanges Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var list = new List<(int, int)>();
        foreach (string rawPart in text.Split(','))
        {
            string part = rawPart.Trim();
            if (part.Length == 0)
            {
                throw new ArgumentException("The page list has an empty entry.", nameof(text));
            }

            int dash = part.IndexOf('-', StringComparison.Ordinal);
            if (dash < 0)
            {
                int p = ParsePage(part, text);
                list.Add((p - 1, p - 1));
                continue;
            }

            string a = part[..dash].Trim();
            string b = part[(dash + 1)..].Trim();
            if (a.Length == 0 && b.Length == 0)
            {
                throw new ArgumentException("A page range needs at least one end.", nameof(text));
            }

            int first = a.Length == 0 ? 1 : ParsePage(a, text);
            int last = b.Length == 0 ? int.MaxValue : ParsePage(b, text);
            if (last < first)
            {
                throw new ArgumentException($"The range '{part}' ends before it starts.", nameof(text));
            }

            list.Add((first - 1, last == int.MaxValue ? int.MaxValue : last - 1));
        }

        return new PdfHtmlPageRanges([.. list]);
    }

    /// <summary>The pages with these zero-based indices.</summary>
    /// <exception cref="ArgumentOutOfRangeException">An index is negative.</exception>
    public static PdfHtmlPageRanges FromIndices(IEnumerable<int> zeroBasedIndices)
    {
        ArgumentNullException.ThrowIfNull(zeroBasedIndices);
        var list = new List<(int, int)>();
        foreach (int i in zeroBasedIndices)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(i, nameof(zeroBasedIndices));
            list.Add((i, i));
        }

        return new PdfHtmlPageRanges([.. list]);
    }

    /// <summary>The zero-based indices that fall inside a document of <paramref name="pageCount"/> pages, ascending, each once.</summary>
    public IReadOnlyList<int> Resolve(int pageCount)
    {
        var seen = new bool[Math.Max(0, pageCount)];
        foreach ((int first, int last) in _ranges)
        {
            int end = Math.Min(last, pageCount - 1);
            for (int i = first; i <= end; i++)
            {
                seen[i] = true;
            }
        }

        var result = new List<int>();
        for (int i = 0; i < seen.Length; i++)
        {
            if (seen[i])
            {
                result.Add(i);
            }
        }

        return result;
    }

    /// <summary>True when some listed page lies beyond a document of <paramref name="pageCount"/> pages.</summary>
    internal bool ReachesBeyond(int pageCount)
    {
        foreach ((int first, int last) in _ranges)
        {
            if (last != int.MaxValue && last >= pageCount)
            {
                return true;
            }

            if (first >= pageCount)
            {
                return true;
            }
        }

        return false;
    }

    private static int ParsePage(string s, string whole)
    {
        if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int p) || p < 1)
        {
            throw new ArgumentException($"'{s}' is not a page number of 1 or more in '{whole}'.", nameof(whole));
        }

        return p;
    }

    /// <inheritdoc/>
    public override string ToString() => string.Join(',', _ranges.Select(static r =>
        r.Last == int.MaxValue ? $"{r.First + 1}-" : r.First == r.Last ? $"{r.First + 1}" : $"{r.First + 1}-{r.Last + 1}"));
}
