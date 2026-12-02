using RecursiveAI.OneHtml;

namespace OnePdf.Html.Render;

/// <summary>
/// Where the HTML of a conversion comes from, and what relative references in it may reach. Create one with a <c>From...</c> method; it is
/// immutable and can be converted more than once. The input is read when the conversion runs, not when the source is made.
/// </summary>
/// <remarks>
/// Relative references (style sheets, images, fonts) are resolved against the input's own address and read only from the input's
/// <em>root folder</em>: the folder of a file, or the folder named for a string, bytes or stream. A reference that leaves that folder,
/// by <c>../</c>, an absolute path or a link that points elsewhere, is refused with a diagnostic. With no folder (a string given alone),
/// no file is read at all. A URL input reads over the network instead (see <see cref="HtmlNetworkOptions"/>).
/// </remarks>
public sealed class HtmlSource
{
    private enum Kind
    {
        Text,
        Bytes,
        File,
        Url,
        Stream,
    }

    private readonly Kind _kind;
    private readonly string? _text;
    private readonly ReadOnlyMemory<byte> _bytes;
    private readonly Stream? _stream;

    private HtmlSource(Kind kind, string? text, ReadOnlyMemory<byte> bytes, Stream? stream, string? path, string? root, Uri? url, string? contentType)
    {
        _kind = kind;
        _text = text;
        _bytes = bytes;
        _stream = stream;
        Path = path;
        RootDirectory = root;
        Url = url;
        ContentType = contentType;
    }

    /// <summary>The file this source reads, or null.</summary>
    public string? Path { get; }

    /// <summary>The folder relative references may read from, or null when there is none.</summary>
    public string? RootDirectory { get; }

    /// <summary>The address this source reads, or null.</summary>
    public Uri? Url { get; }

    internal string? ContentType { get; }

    internal bool IsUrl => _kind == Kind.Url;

    /// <summary>HTML held in a string.</summary>
    /// <param name="html">The document source.</param>
    /// <param name="rootDirectory">The folder relative references are read from, or null to read no files.</param>
    public static HtmlSource FromHtml(string html, string? rootDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        return new HtmlSource(Kind.Text, html, default, null, null, FullDirectory(rootDirectory), null, null);
    }

    /// <summary>HTML bytes in any encoding a browser would guess, by byte order mark, <c>charset</c> or <c>&lt;meta&gt;</c>.</summary>
    /// <param name="html">The document bytes; read by reference, so leave them alone until the conversion is done.</param>
    /// <param name="rootDirectory">The folder relative references are read from, or null to read no files.</param>
    /// <param name="contentType">A <c>Content-Type</c> header value naming the charset, or null.</param>
    public static HtmlSource FromBytes(ReadOnlyMemory<byte> html, string? rootDirectory = null, string? contentType = null) =>
        new(Kind.Bytes, null, html, null, null, FullDirectory(rootDirectory), null, contentType);

    /// <summary>HTML read from a stream to its end when the conversion runs (the stream is left open; a batch must not share one).</summary>
    /// <param name="html">A readable stream of HTML bytes.</param>
    /// <param name="rootDirectory">The folder relative references are read from, or null to read no files.</param>
    /// <param name="contentType">A <c>Content-Type</c> header value naming the charset, or null.</param>
    public static HtmlSource FromStream(Stream html, string? rootDirectory = null, string? contentType = null)
    {
        ArgumentNullException.ThrowIfNull(html);
        return new HtmlSource(Kind.Stream, null, default, html, null, FullDirectory(rootDirectory), null, contentType);
    }

    /// <summary>An HTML file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="rootDirectory">The folder relative references may read from. Default null: the file's own folder.</param>
    public static HtmlSource FromFile(string path, string? rootDirectory = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string full = System.IO.Path.GetFullPath(path);
        string root = FullDirectory(rootDirectory) ?? System.IO.Path.GetDirectoryName(full) ?? full;
        return new HtmlSource(Kind.File, null, default, null, full, root, null, null);
    }

    /// <summary>A page fetched over <c>http</c> or <c>https</c>; it and its resources are read over the network.</summary>
    /// <param name="url">An absolute <c>http</c> or <c>https</c> address without credentials.</param>
    /// <exception cref="ArgumentException">The address is not an absolute <c>http</c> or <c>https</c> URL, or carries credentials.</exception>
    public static HtmlSource FromUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) || url.UserInfo.Length > 0)
        {
            throw new ArgumentException("A URL input must be an absolute http or https address without credentials.", nameof(url));
        }

        return new HtmlSource(Kind.Url, null, default, null, null, null, url, null);
    }

    /// <summary>A page fetched over <c>http</c> or <c>https</c>.</summary>
    /// <param name="url">An absolute <c>http</c> or <c>https</c> address without credentials.</param>
    /// <exception cref="ArgumentException">The address is not valid.</exception>
    public static HtmlSource FromUrl(string url)
    {
        ArgumentException.ThrowIfNullOrEmpty(url);
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? u))
        {
            throw new ArgumentException("A URL input must be an absolute http or https address.", nameof(url));
        }

        return FromUrl(u);
    }

    private static string? FullDirectory(string? dir) => string.IsNullOrEmpty(dir) ? null : System.IO.Path.GetFullPath(dir);

    /// <summary>What reading the input gave: the text, the address relative references resolve against, and what the fetch sent.</summary>
    internal readonly record struct Loaded(string Html, string? BaseUrl, Document? Parsed, string? Root);

    internal Loaded Read(HtmlToPdfOptions options, ResourceLoader loader, CancellationToken ct)
    {
        long max = options.Limits.MaxInputBytes;
        switch (_kind)
        {
            case Kind.Text:
                if (_text!.Length > max)
                {
                    throw TooBig(max);
                }

                return new Loaded(_text, RootBase(), null, RootDirectory);
            case Kind.Bytes:
                if (_bytes.Length > max)
                {
                    throw TooBig(max);
                }

                return Decode(_bytes, ContentType, RootBase(), RootDirectory, options, ct);
            case Kind.Stream:
                return Decode(ReadAll(_stream!, max, ct), ContentType, RootBase(), RootDirectory, options, ct);
            case Kind.File:
                try
                {
                    using var fs = new FileStream(Path!, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
                    if (fs.Length > max)
                    {
                        throw TooBig(max);
                    }

                    return Decode(ReadAll(fs, max, ct), null, new Uri(Path!).AbsoluteUri, RootDirectory, options, ct);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new HtmlToPdfException(HtmlToPdfFailure.Input, "The HTML file could not be read: " + e.Message, e);
                }

            default:
                (byte[] body, string? type, Uri final) = loader.FetchDocument(Url!, ct);
                return Decode(body, type, final.AbsoluteUri, null, options, ct);
        }
    }

    private string? RootBase()
    {
        if (RootDirectory is null)
        {
            return null;
        }

        string dir = RootDirectory.EndsWith(System.IO.Path.DirectorySeparatorChar) ? RootDirectory : RootDirectory + System.IO.Path.DirectorySeparatorChar;
        return new Uri(dir).AbsoluteUri;
    }

    private static HtmlToPdfException TooBig(long max) =>
        new(HtmlToPdfFailure.Input, "The HTML input is larger than the limit of " + max + " bytes.");

    private static byte[] ReadAll(Stream s, long max, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        byte[] buffer = new byte[81920];
        int n;
        while ((n = s.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            if (ms.Length + n > max)
            {
                throw TooBig(max);
            }

            ms.Write(buffer, 0, n);
        }

        return ms.ToArray();
    }

    private static Loaded Decode(ReadOnlyMemory<byte> bytes, string? contentType, string? baseUrl, string? root, HtmlToPdfOptions options, CancellationToken ct)
    {
        try
        {
            // The browser algorithm: byte order mark, the charset of the transport, a <meta> prescan, then windows-1252. UTF-8 is
            // by far the common answer for new documents, but only a declaration or a mark is allowed to say so.
            Document doc = Document.Parse(bytes, new ParseOptions { ContentType = contentType }, ct);
            return new Loaded(doc.Source.Text, baseUrl, doc, root);
        }
        catch (HtmlLimitExceededException e)
        {
            throw new HtmlToPdfException(HtmlToPdfFailure.Limit, "The HTML is over a parser limit: " + e.Message, e);
        }
    }
}
