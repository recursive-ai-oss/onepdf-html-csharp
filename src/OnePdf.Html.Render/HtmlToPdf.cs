namespace OnePdf.Html.Render;

/// <summary>What converting one input of a batch did.</summary>
public sealed class HtmlToPdfBatchItem
{
    internal HtmlToPdfBatchItem(int index, string? inputPath, string? outputPath, HtmlToPdfResult? result, Exception? error)
    {
        Index = index;
        InputPath = inputPath;
        OutputPath = outputPath;
        Result = result;
        Error = error;
    }

    /// <summary>The position of the input in the batch.</summary>
    public int Index { get; }

    /// <summary>The input file for a file batch, else null.</summary>
    public string? InputPath { get; }

    /// <summary>The PDF file written for a file batch, else null.</summary>
    public string? OutputPath { get; }

    /// <summary>The result, or null when the input failed. In a batch of sources, <see cref="HtmlToPdfResult.Bytes"/> holds the PDF.</summary>
    public HtmlToPdfResult? Result { get; }

    /// <summary>Why the input failed, or null when it did not.</summary>
    public Exception? Error { get; }

    /// <summary>True when the input produced a PDF.</summary>
    public bool Succeeded => Error is null;
}

/// <summary>
/// The happy path from HTML to PDF: one call from a string, file, stream or URL to a PDF, and batches of inputs in parallel. Everything
/// here is built on <see cref="HtmlToPdfConverter"/>, which converts one <see cref="HtmlSource"/> at a time with full options.
/// </summary>
/// <remarks>
/// The defaults are those of <see cref="HtmlToPdfOptions"/>: A4 with 0.5 inch margins unless the document's <c>@page</c> says otherwise, a
/// tagged PDF with bookmarks from the headings, web and in-document links, and no network access except for a URL input. No script runs.
/// </remarks>
public static class HtmlToPdf
{
    /// <summary>Converts an HTML string to a PDF.</summary>
    /// <param name="html">The document source.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="rootDirectory">The folder relative references (style sheets, images, fonts) may read from; null reads no files.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>The PDF.</returns>
    /// <exception cref="HtmlToPdfException">The conversion failed.</exception>
    public static byte[] ConvertHtml(string html, HtmlToPdfOptions? options = null, string? rootDirectory = null, CancellationToken cancellationToken = default) =>
        Convert(HtmlSource.FromHtml(html, rootDirectory), options, cancellationToken);

    /// <summary>Converts an HTML string and writes the PDF to <paramref name="output"/>, which is left open.</summary>
    /// <param name="html">The document source.</param>
    /// <param name="output">A writable stream.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="rootDirectory">The folder relative references may read from; null reads no files.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    public static HtmlToPdfResult ConvertHtml(string html, Stream output, HtmlToPdfOptions? options = null, string? rootDirectory = null, CancellationToken cancellationToken = default) =>
        new HtmlToPdfConverter(options).Convert(HtmlSource.FromHtml(html, rootDirectory), output, cancellationToken);

    /// <summary>Converts an HTML file to a PDF held in memory. Relative references may read from the file's folder.</summary>
    /// <param name="path">The HTML file.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <returns>The PDF.</returns>
    public static byte[] ConvertFile(string path, HtmlToPdfOptions? options = null, CancellationToken cancellationToken = default) =>
        Convert(HtmlSource.FromFile(path), options, cancellationToken);

    /// <summary>Converts an HTML file and writes the PDF to <paramref name="outputPath"/>. Relative references may read from the file's folder.</summary>
    /// <param name="path">The HTML file.</param>
    /// <param name="outputPath">The PDF file to create or replace; nothing is left behind if the conversion fails.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    public static HtmlToPdfResult ConvertFile(string path, string outputPath, HtmlToPdfOptions? options = null, CancellationToken cancellationToken = default) =>
        new HtmlToPdfConverter(options).Convert(HtmlSource.FromFile(path), outputPath, cancellationToken);

    /// <summary>Converts HTML read from a stream (to its end; left open) to a PDF.</summary>
    /// <param name="html">A readable stream of HTML bytes in any encoding a browser would detect.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="rootDirectory">The folder relative references may read from; null reads no files.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    public static byte[] ConvertStream(Stream html, HtmlToPdfOptions? options = null, string? rootDirectory = null, CancellationToken cancellationToken = default) =>
        Convert(HtmlSource.FromStream(html, rootDirectory), options, cancellationToken);

    /// <summary>Fetches a page over <c>http</c> or <c>https</c> and converts it to a PDF, fetching the style sheets, images and fonts it refers to.</summary>
    /// <param name="url">An absolute <c>http</c> or <c>https</c> address.</param>
    /// <param name="options">Options; null for the defaults. <see cref="HtmlToPdfOptions.Network"/> sets the limits; the page's own host is trusted.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    /// <exception cref="HtmlToPdfException">The page could not be fetched or converted.</exception>
    public static byte[] ConvertUrl(string url, HtmlToPdfOptions? options = null, CancellationToken cancellationToken = default) =>
        Convert(HtmlSource.FromUrl(url), options, cancellationToken);

    /// <summary>Converts <paramref name="source"/> to a PDF held in memory.</summary>
    /// <param name="source">The HTML.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    public static byte[] Convert(HtmlSource source, HtmlToPdfOptions? options = null, CancellationToken cancellationToken = default) =>
        new HtmlToPdfConverter(options).Convert(source, cancellationToken).Bytes!;

    /// <summary>Converts <paramref name="source"/> on a worker thread.</summary>
    /// <param name="source">The HTML.</param>
    /// <param name="options">Options; null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the conversion.</param>
    public static async Task<byte[]> ConvertAsync(HtmlSource source, HtmlToPdfOptions? options = null, CancellationToken cancellationToken = default) =>
        (await new HtmlToPdfConverter(options).ConvertAsync(source, cancellationToken).ConfigureAwait(false)).Bytes!;

    /// <summary>
    /// Converts several inputs in parallel. Each PDF is the same bytes the input would give converted alone. An input that fails is reported
    /// in its item and does not stop the others.
    /// </summary>
    /// <param name="sources">The inputs. Their order is the order of the result.</param>
    /// <param name="options">Options for every input; null for the defaults. <see cref="HtmlToPdfOptions.MaxDegreeOfParallelism"/> bounds the parallelism.</param>
    /// <param name="cancellationToken">Cancels the batch.</param>
    /// <returns>One item per input, in input order, each holding the PDF in <see cref="HtmlToPdfResult.Bytes"/> or the error.</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public static IReadOnlyList<HtmlToPdfBatchItem> ConvertAll(IEnumerable<HtmlSource> sources, HtmlToPdfOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var converter = new HtmlToPdfConverter(options);
        HtmlSource[] list = [.. sources];
        var items = new HtmlToPdfBatchItem[list.Length];
        Parallel.For(0, list.Length, ParallelOptions(converter.Options, cancellationToken), i =>
        {
            try
            {
                items[i] = new HtmlToPdfBatchItem(i, list[i].Path, null, converter.Convert(list[i], cancellationToken), null);
            }
            catch (Exception e) when (e is HtmlToPdfException or IOException or UnauthorizedAccessException)
            {
                items[i] = new HtmlToPdfBatchItem(i, list[i].Path, null, null, e);
            }
        });
        return items;
    }

    /// <summary>
    /// Converts HTML files in parallel, each to a PDF of the same name with the extension <c>.pdf</c> in <paramref name="outputDirectory"/>
    /// (created if needed). Two inputs that would give the same name get <c>-2</c>, <c>-3</c> and so on in input order. An input that
    /// fails is reported in its item, leaves no file, and does not stop the others.
    /// </summary>
    /// <param name="inputPaths">The HTML files. Relative references in each may read from its own folder.</param>
    /// <param name="outputDirectory">Where the PDFs go.</param>
    /// <param name="options">Options for every input; null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the batch.</param>
    /// <returns>One item per input, in input order.</returns>
    public static IReadOnlyList<HtmlToPdfBatchItem> ConvertFiles(IEnumerable<string> inputPaths, string outputDirectory, HtmlToPdfOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inputPaths);
        ArgumentException.ThrowIfNullOrEmpty(outputDirectory);
        var converter = new HtmlToPdfConverter(options);
        string[] inputs = [.. inputPaths];
        Directory.CreateDirectory(outputDirectory);
        string[] outputs = new string[inputs.Length];
        var taken = new HashSet<string>(OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        for (int i = 0; i < inputs.Length; i++)
        {
            string stem = Path.GetFileNameWithoutExtension(inputs[i]);
            string name = stem + ".pdf";
            for (int n = 2; !taken.Add(name); n++)
            {
                name = stem + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".pdf";
            }

            outputs[i] = Path.Combine(outputDirectory, name);
        }

        var items = new HtmlToPdfBatchItem[inputs.Length];
        Parallel.For(0, inputs.Length, ParallelOptions(converter.Options, cancellationToken), i =>
        {
            try
            {
                items[i] = new HtmlToPdfBatchItem(i, inputs[i], outputs[i], converter.Convert(HtmlSource.FromFile(inputs[i]), outputs[i], cancellationToken), null);
            }
            catch (Exception e) when (e is HtmlToPdfException or IOException or UnauthorizedAccessException)
            {
                items[i] = new HtmlToPdfBatchItem(i, inputs[i], outputs[i], null, e);
            }
        });
        return items;
    }

    private static ParallelOptions ParallelOptions(HtmlToPdfOptions options, CancellationToken ct) => new()
    {
        CancellationToken = ct,
        MaxDegreeOfParallelism = options.MaxDegreeOfParallelism > 0 ? options.MaxDegreeOfParallelism : Math.Min(4, Environment.ProcessorCount),
    };
}
