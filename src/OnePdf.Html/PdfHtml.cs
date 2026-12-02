using System.Text;

namespace OnePdf.Html;

/// <summary>What a path- or stream-based conversion did.</summary>
public sealed class PdfHtmlResult
{
    internal PdfHtmlResult(int pageCount, IReadOnlyList<PdfHtmlDiagnostic> diagnostics)
    {
        PageCount = pageCount;
        Diagnostics = diagnostics;
    }

    /// <summary>The number of pages written.</summary>
    public int PageCount { get; }

    /// <summary>What OnePDF reported about the file and what the converter dropped, repaired or reduced.</summary>
    public IReadOnlyList<PdfHtmlDiagnostic> Diagnostics { get; }
}

/// <summary>
/// The happy path: one call from a PDF to HTML. Everything here is built on <see cref="PdfHtmlConverter"/>, which gives per-page control and custom output.
/// The output never contains script, never refers to a remote resource and keeps only web, mail and in-document links.
/// </summary>
public static class PdfHtml
{
    /// <summary>Converts a PDF file to one HTML document, returned as text, with images inline.</summary>
    /// <param name="path">The PDF file.</param>
    /// <param name="options">Options; null means <see cref="PdfHtmlOptions.Default"/> (reflowing HTML, every page). Output layout and asset mode do not apply: the result is one document with inline images.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="PdfPasswordException">The document needs a password the options do not have.</exception>
    /// <exception cref="PdfFormatException">The file is not a readable PDF.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static string Convert(string path, PdfHtmlOptions? options = null, CancellationToken cancellationToken = default)
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(path, options);
        return ToText(c, cancellationToken);
    }

    /// <summary>Converts a PDF read from a stream (to its end; the stream is left open) to one HTML document, returned as text.</summary>
    public static string Convert(Stream pdf, PdfHtmlOptions? options = null, CancellationToken cancellationToken = default)
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, options);
        return ToText(c, cancellationToken);
    }

    /// <summary>Converts a PDF held in memory to one HTML document, returned as text.</summary>
    public static string Convert(ReadOnlyMemory<byte> pdf, PdfHtmlOptions? options = null, CancellationToken cancellationToken = default)
    {
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, options);
        return ToText(c, cancellationToken);
    }

    /// <summary>
    /// Converts a PDF file and writes the result to <paramref name="outputPath"/>: an HTML file for <see cref="PdfHtmlOutputLayout.SingleFile"/>, or a
    /// directory with <c>page-0001.html</c>, ... and <c>index.html</c> for <see cref="PdfHtmlOutputLayout.PagePerFile"/>. With <see cref="PdfHtmlAssetMode.Files"/>
    /// images are written beside the HTML. If the conversion fails or is cancelled, the files it created are removed.
    /// </summary>
    public static PdfHtmlResult Convert(string path, string outputPath, PdfHtmlOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        options ??= PdfHtmlOptions.Default;
        using PdfHtmlConverter c = PdfHtmlConverter.Open(path, options);
        return ToFiles(c, outputPath, options, cancellationToken);
    }

    /// <summary>Converts a PDF held in memory and writes the result to <paramref name="outputPath"/> as the file overload does.</summary>
    public static PdfHtmlResult Convert(ReadOnlyMemory<byte> pdf, string outputPath, PdfHtmlOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(outputPath);
        options ??= PdfHtmlOptions.Default;
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, options);
        return ToFiles(c, outputPath, options, cancellationToken);
    }

    /// <summary>Converts a PDF stream and writes one HTML document, with images inline, to <paramref name="output"/> (left open).</summary>
    public static PdfHtmlResult Convert(Stream pdf, Stream output, PdfHtmlOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        using PdfHtmlConverter c = PdfHtmlConverter.Open(pdf, options);
        using var sink = new PdfHtmlStreamSink(output);
        c.ConvertTo(sink, cancellationToken);
        return new PdfHtmlResult(c.SelectedPages.Count, c.Diagnostics);
    }

    private static string ToText(PdfHtmlConverter c, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        using (var sink = new PdfHtmlStreamSink(ms))
        {
            c.ConvertTo(sink, ct);
        }

        return new UTF8Encoding(false).GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static PdfHtmlResult ToFiles(PdfHtmlConverter c, string outputPath, PdfHtmlOptions options, CancellationToken ct)
    {
        using var sink = new PdfHtmlFileSink(outputPath, options.Layout, options.Assets);
        try
        {
            c.ConvertTo(sink, ct);
        }
        catch
        {
            sink.Abort();
            throw;
        }

        return new PdfHtmlResult(c.SelectedPages.Count, c.Diagnostics);
    }
}
