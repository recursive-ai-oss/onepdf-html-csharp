using System.Text;

namespace OnePdf.Html;

/// <summary>Writes the whole conversion to one stream as a single UTF-8 HTML document, with images inline. Pages are written as they arrive.</summary>
public sealed class PdfHtmlStreamSink : IPdfHtmlSink, IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly StreamWriter _writer;

    /// <summary>Creates a sink over <paramref name="output"/>.</summary>
    /// <param name="output">A writable stream. It is flushed at the end of the document and left open.</param>
    public PdfHtmlStreamSink(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!output.CanWrite)
        {
            throw new ArgumentException("The stream is not writable.", nameof(output));
        }

        _writer = new StreamWriter(output, Utf8, 64 * 1024, leaveOpen: true) { NewLine = "\n" };
    }

    /// <inheritdoc/>
    public PdfHtmlAssetMode AssetMode => PdfHtmlAssetMode.Inline;

    /// <inheritdoc/>
    public bool PagesShareDocument => true;

    /// <inheritdoc/>
    public string AssetPathPrefix => string.Empty;

    /// <inheritdoc/>
    public string GetPageUrl(int pageIndex) => "#page-" + (pageIndex + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <inheritdoc/>
    public void BeginDocument(PdfHtmlDocumentShell shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        _writer.Write(shell.Prefix);
        _suffix = shell.Suffix;
    }

    private string _suffix = string.Empty;

    /// <inheritdoc/>
    public void WritePage(PdfHtmlPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        _writer.Write(page.Html);
        _writer.Write('\n');
    }

    /// <inheritdoc/>
    public void EndDocument(PdfHtmlIndex index)
    {
        _writer.Write(_suffix);
        _writer.Flush();
    }

    /// <summary>Flushes and releases the writer; the output stream stays open.</summary>
    public void Dispose() => _writer.Dispose();
}
