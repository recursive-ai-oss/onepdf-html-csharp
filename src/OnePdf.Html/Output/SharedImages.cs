using System.Text;

namespace OnePdf.Html;

/// <summary>
/// Writes a picture that several pages of one HTML document use once. A fixed-layout page defines each picture in its own definition block under
/// an id made from the picture's bytes and draws it with a <c>use</c> element; this keeps the first definition in page order and removes the
/// later ones, because the later pages' <c>use</c> elements find the first one by id.
/// </summary>
internal sealed class SharedImages
{
    private const string Open = "<image id=\"h";
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>The page with definitions of pictures earlier pages already hold taken out; the page itself when there is nothing to remove.</summary>
    internal PdfHtmlPage Apply(PdfHtmlPage page)
    {
        string html = page.Html;
        StringBuilder? sb = null;
        int copied = 0;
        int from = 0;
        while (true)
        {
            int i = html.IndexOf(Open, from, StringComparison.Ordinal);
            if (i < 0)
            {
                break;
            }

            int idStart = i + Open.Length - 1;
            int idEnd = html.IndexOf('"', idStart);
            if (idEnd < 0)
            {
                break;
            }

            int end = html.IndexOf("</image>", idEnd, StringComparison.Ordinal);
            if (end < 0)
            {
                break;
            }

            end += "</image>".Length;
            from = end;
            if (_seen.Add(html.Substring(idStart, idEnd - idStart)))
            {
                continue;
            }

            sb ??= new StringBuilder(html.Length);
            sb.Append(html, copied, i - copied);
            copied = end;
        }

        if (sb is null)
        {
            return page;
        }

        sb.Append(html, copied, html.Length - copied);
        return new PdfHtmlPage(page.PageIndex, page.Width, page.Height, sb.ToString(), page.Assets, page.Diagnostics);
    }
}
