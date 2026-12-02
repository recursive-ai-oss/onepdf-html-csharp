using System.Text;

namespace OnePdf.Html.Render;

/// <summary>
/// Answers the renderer's requests for style sheets, images and fonts. It is the only place a conversion touches the file system or the
/// network, and it enforces the rules in <see cref="HtmlSource"/> and <see cref="HtmlNetworkOptions"/>: files only below the input's
/// folder, <c>http</c>/<c>https</c> only and only when allowed, and the limits of <see cref="HtmlResourceLimits"/>. A refused or missing
/// resource is skipped with a diagnostic; it never stops the conversion.
/// </summary>
internal sealed class ResourceLoader : IDisposable
{
    private readonly HtmlToPdfOptions _options;
    private readonly string? _root;
    private readonly string? _realRoot;
    private readonly HttpFetcher? _http;
    private readonly List<HtmlToPdfDiagnostic> _diagnostics;
    private readonly Dictionary<string, byte[]?> _cache = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly CancellationToken _ct;
    private long _total;
    private bool _countReported;
    private bool _totalReported;

    public ResourceLoader(HtmlToPdfOptions options, string? root, bool network, Uri? trustedOrigin, List<HtmlToPdfDiagnostic> diagnostics, CancellationToken ct)
    {
        _options = options;
        _root = root;
        _diagnostics = diagnostics;
        _ct = ct;
        _realRoot = root is null ? null : RealPath(root);
        if (network)
        {
            _http = new HttpFetcher(options.Network, trustedOrigin);
        }
    }

    public void Dispose() => _http?.Dispose();

    /// <summary>Fetches the input page itself. A failure is an error, not a skipped resource.</summary>
    public (byte[] Body, string? ContentType, Uri FinalUri) FetchDocument(Uri url, CancellationToken ct)
    {
        if (_http is null)
        {
            throw new HtmlToPdfException(HtmlToPdfFailure.Network, "Network access is off.");
        }

        HttpFetcher.Result r = _http.Fetch(url, _options.Limits.MaxInputBytes, ct);
        if (r.Body is null)
        {
            HtmlToPdfFailure why = r.Refusal == HttpFetcher.RefusalKind.TooLarge ? HtmlToPdfFailure.Input : HtmlToPdfFailure.Network;
            throw new HtmlToPdfException(why, "The page " + url + " could not be fetched: " + r.Message);
        }

        return (r.Body, r.ContentType, r.FinalUri);
    }

    /// <summary>The callback handed to the renderer.</summary>
    public byte[]? Load(string address)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(address, out byte[]? cached))
            {
                return cached;
            }

            byte[]? result = LoadCore(address);
            _cache[address] = result;
            return result;
        }
    }

    private byte[]? LoadCore(string address)
    {
        if (_options.Resources?.Invoke(address) is { } custom)
        {
            return custom;
        }

        if (address.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return LoadData(address);
        }

        if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri))
        {
            Refuse("resource-refused", "The reference '" + Shorten(address) + "' is relative and the input has no folder or address to resolve it against.");
            return null;
        }

        if (_cache.Count >= _options.Limits.MaxResources)
        {
            if (!_countReported)
            {
                _countReported = true;
                Warn("resource-limit", "More than " + _options.Limits.MaxResources + " resources were requested; the rest are skipped.");
            }

            return null;
        }

        switch (uri.Scheme)
        {
            case "file":
                return LoadFile(uri);
            case "http":
            case "https":
                return LoadWeb(uri);
            default:
                Refuse("resource-refused", "The resource '" + Shorten(address) + "' uses the scheme '" + uri.Scheme + "', which is never fetched.");
                return null;
        }
    }

    private byte[]? LoadData(string address)
    {
        // data:[<media type>][;base64],<data>. RFC 2397; the payload is bounded by the resource limit before decoding.
        int comma = address.IndexOf(',', StringComparison.Ordinal);
        if (comma < 0)
        {
            return null;
        }

        long limit = _options.Limits.MaxResourceBytes;
        string payload = address[(comma + 1)..];
        if (payload.Length > limit * 2)
        {
            Warn("resource-limit", "A data: resource is larger than the limit of " + limit + " bytes and is skipped.");
            return null;
        }

        bool base64 = address.AsSpan(0, comma).EndsWith(";base64", StringComparison.OrdinalIgnoreCase);
        try
        {
            byte[] bytes = base64 ? Convert.FromBase64String(payload.Replace(" ", string.Empty, StringComparison.Ordinal)) : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
            return Account(bytes, "a data: resource");
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private byte[]? LoadFile(Uri uri)
    {
        if (_root is null || _realRoot is null)
        {
            Refuse("resource-refused", "The file '" + Shorten(uri.AbsoluteUri) + "' was not read: the input has no folder to read files from.");
            return null;
        }

        if (!uri.IsFile || uri.IsUnc || uri.Host.Length > 0)
        {
            Refuse("resource-refused", "The file reference '" + Shorten(uri.AbsoluteUri) + "' names another host.");
            return null;
        }

        string path;
        try
        {
            path = Path.GetFullPath(uri.LocalPath);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            Refuse("resource-refused", "The file reference '" + Shorten(uri.AbsoluteUri) + "' is not a usable path.");
            return null;
        }

        if (!IsInside(_root, path) || !IsInside(_realRoot, RealPath(path)))
        {
            Refuse("resource-refused", "The file '" + Shorten(path) + "' is outside the input's folder and was not read.");
            return null;
        }

        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
            long limit = _options.Limits.MaxResourceBytes;
            if (fs.Length > limit)
            {
                Warn("resource-limit", "The file '" + Shorten(path) + "' is " + fs.Length + " bytes, over the limit of " + limit + ", and was skipped.");
                return null;
            }

            if (_total + fs.Length > _options.Limits.MaxTotalBytes)
            {
                ReportTotal();
                return null;
            }

            byte[] bytes = new byte[(int)fs.Length];
            fs.ReadExactly(bytes);
            return Account(bytes, "the file");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Warn("resource-missing", "The file '" + Shorten(path) + "' could not be read: " + e.Message);
            return null;
        }
    }

    private byte[]? LoadWeb(Uri uri)
    {
        if (_http is null)
        {
            Refuse("resource-refused", "'" + Shorten(uri.AbsoluteUri) + "' was not fetched: network access is off.");
            return null;
        }

        long room = Math.Min(_options.Limits.MaxResourceBytes, _options.Limits.MaxTotalBytes - _total);
        if (room <= 0)
        {
            ReportTotal();
            return null;
        }

        HttpFetcher.Result r = _http.Fetch(uri, room, _ct);
        if (r.Body is null)
        {
            if (r.Refusal == HttpFetcher.RefusalKind.TooLarge && room < _options.Limits.MaxResourceBytes)
            {
                ReportTotal();
            }
            else
            {
                Warn(r.Refusal == HttpFetcher.RefusalKind.Policy ? "resource-refused" : "resource-missing", "'" + Shorten(uri.AbsoluteUri) + "' was not loaded: " + r.Message);
            }

            return null;
        }

        return Account(r.Body, "'" + Shorten(uri.AbsoluteUri) + "'");
    }

    private byte[]? Account(byte[] bytes, string what)
    {
        if (bytes.Length > _options.Limits.MaxResourceBytes)
        {
            Warn("resource-limit", what + " is " + bytes.Length + " bytes, over the limit of " + _options.Limits.MaxResourceBytes + ", and was skipped.");
            return null;
        }

        if (_total + bytes.Length > _options.Limits.MaxTotalBytes)
        {
            ReportTotal();
            return null;
        }

        _total += bytes.Length;
        return bytes;
    }

    private void ReportTotal()
    {
        if (!_totalReported)
        {
            _totalReported = true;
            Warn("resource-limit", "The resources add up to more than " + _options.Limits.MaxTotalBytes + " bytes; the rest are skipped.");
        }
    }

    private void Refuse(string code, string message) => Warn(code, message);

    private void Warn(string code, string message)
    {
        if (_diagnostics.Count < 1000)
        {
            _diagnostics.Add(new HtmlToPdfDiagnostic(HtmlToPdfSeverity.Warning, code, message));
        }
    }

    internal static string Shorten(string s) => s.Length <= 160 ? s : string.Concat(s.AsSpan(0, 157), "...");

    private static bool IsInside(string root, string path)
    {
        string r = root.Length > 0 && root[^1] == Path.DirectorySeparatorChar ? root : root + Path.DirectorySeparatorChar;
        return path.StartsWith(r, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    // The path with every link on the way followed, so a link inside the folder that points outside it does not pass for a file inside.
    // A path that does not exist (yet) keeps its text from the first missing part on.
    private static string RealPath(string path)
    {
        string full = Path.GetFullPath(path);
        string? current = Path.GetPathRoot(full);
        if (current is null)
        {
            return full;
        }

        string rest = full[current.Length..];
        int hops = 0;
        foreach (string part in rest.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            string next = Path.Combine(current, part);
            FileSystemInfo info = Directory.Exists(next) ? new DirectoryInfo(next) : new FileInfo(next);
            if (info.Exists && info.LinkTarget is not null && ++hops <= 40)
            {
                FileSystemInfo? target = info.ResolveLinkTarget(true);
                if (target is not null)
                {
                    next = target.FullName;
                }
            }

            current = next;
        }

        return current;
    }
}
