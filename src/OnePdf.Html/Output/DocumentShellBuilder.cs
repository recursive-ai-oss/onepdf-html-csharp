using System.Globalization;
using RecursiveAI.OneHtml.Mutation;

namespace OnePdf.Html;

/// <summary>Builds the head and the frame around the pages from the document's metadata.</summary>
internal static class DocumentShellBuilder
{
    private const string Marker = "@@onepdf-pages@@";
    private const int MaxMeta = 4096;

    internal static PdfHtmlDocumentShell Build(DocumentContext ctx, PageEmitter emitter, SemanticFaces? faces = null)
    {
        PdfDocument doc = ctx.Document;
        var b = new HtmlBuilder();
        MutableNode html = HtmlBuilder.Find(b.Document.Root, "html");
        MutableNode head = HtmlBuilder.Find(b.Document.Root, "head");
        MutableNode body = HtmlBuilder.Find(b.Document.Root, "body");

        string? lang = SafeLang(doc.Language);
        if (lang is not null)
        {
            html.SetAttribute("lang", lang);
        }

        string title = Title(ctx);
        b.Add(head, "meta", ("charset", "utf-8"));
        b.Add(head, "meta", ("name", "viewport"), ("content", "width=device-width, initial-scale=1"));
        b.AddText(b.Add(head, "title"), title);
        DocumentInfo info = doc.Info;
        Meta(b, head, "author", info.Author);
        Meta(b, head, "description", info.Subject);
        Meta(b, head, "keywords", info.Keywords);
        Meta(b, head, "application-name", info.Creator);
        Meta(b, head, "generator", "RecursiveAI.OnePdf.Html");
        Meta(b, head, "dcterms.created", Date(info.CreationDate));
        Meta(b, head, "dcterms.modified", Date(info.ModificationDate));
        b.AddText(b.Add(head, "style"), emitter.CssFor(ctx, faces));

        body.SetAttribute("class", emitter.BodyClass);
        (emitter.WrapInMain ? b.Add(body, "main") : body).AppendChild(b.Document.CreateComment(Marker));

        string full = "<!DOCTYPE html>\n" + b.Serialize(html) + "\n";
        string marker = "<!--" + Marker + "-->";
        int at = full.IndexOf(marker, StringComparison.Ordinal);
        return new PdfHtmlDocumentShell(full[..at] + "\n", "\n" + full[(at + marker.Length)..], title);
    }

    internal static PdfHtmlIndex BuildIndex(DocumentContext ctx, IPdfHtmlSink sink, PdfHtmlDocumentShell shell)
    {
        var b = new HtmlBuilder();
        MutableNode html = HtmlBuilder.Find(b.Document.Root, "html");
        MutableNode head = HtmlBuilder.Find(b.Document.Root, "head");
        MutableNode body = HtmlBuilder.Find(b.Document.Root, "body");
        string? lang = SafeLang(ctx.Document.Language);
        if (lang is not null)
        {
            html.SetAttribute("lang", lang);
        }

        b.Add(head, "meta", ("charset", "utf-8"));
        b.Add(head, "meta", ("name", "viewport"), ("content", "width=device-width, initial-scale=1"));
        b.AddText(b.Add(head, "title"), shell.Title);
        b.AddText(b.Add(body, "h1"), shell.Title);
        MutableNode nav = b.Add(body, "nav", ("aria-label", "Pages"));
        MutableNode ol = b.Add(nav, "ol", ("style", "list-style:none;padding:0"));
        foreach (int i in ctx.SelectedPages)
        {
            MutableNode li = b.Add(ol, "li");
            string n = (i + 1).ToString(CultureInfo.InvariantCulture);
            string? label = ctx.Document.PageLabels?.GetLabel(i);
            b.AddText(b.Add(li, "a", ("href", sink.GetPageUrl(i))), label is { Length: > 0 and <= 64 } ? "Page " + n + " (" + label + ")" : "Page " + n);
        }

        return new PdfHtmlIndex("<!DOCTYPE html>\n" + b.Serialize(html) + "\n");
    }

    private static string Title(DocumentContext ctx)
    {
        string? t = Clip(ctx.Document.Info.Title) ?? Clip(ctx.Document.Xmp?.Title) ?? ctx.Input.FileStem;
        return string.IsNullOrWhiteSpace(t) ? "PDF document" : t;
    }

    private static string? Clip(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
        {
            return null;
        }

        s = s.Trim();
        return s.Length > MaxMeta ? s[..MaxMeta] : s;
    }

    private static void Meta(HtmlBuilder b, MutableNode head, string name, string? value)
    {
        string? v = Clip(value);
        if (v is not null)
        {
            b.Add(head, "meta", ("name", name), ("content", v));
        }
    }

    private static string? Date(DateTimeOffset? d) => d?.ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);

    /// <summary>A language tag from the file is kept only when it looks like one (letters, digits and hyphens).</summary>
    internal static string? SafeLang(string? lang)
    {
        if (string.IsNullOrEmpty(lang) || lang.Length > 35)
        {
            return null;
        }

        foreach (char c in lang)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c == '-'))
            {
                return null;
            }
        }

        return lang;
    }
}
