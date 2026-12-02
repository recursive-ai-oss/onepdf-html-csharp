using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace OnePdf.Html.Render;

/// <summary>
/// A small, strict HTTP client for fetching an input page and its resources: <c>http</c> and <c>https</c> only, redirects followed by hand
/// and each hop checked, size and time bounded, and the address of every connection checked on the connection itself. See
/// <see cref="HtmlNetworkOptions"/> for the rules.
/// </summary>
internal sealed class HttpFetcher : IDisposable
{
    internal enum RefusalKind
    {
        None,
        Policy,
        TooLarge,
        Failed,
    }

    internal readonly record struct Result(byte[]? Body, string? ContentType, Uri FinalUri, RefusalKind Refusal, string Message);

    private sealed class AddressRefusedException : IOException
    {
        public AddressRefusedException(string message)
            : base(message)
        {
        }
    }

    private readonly HtmlNetworkOptions _options;
    private readonly Uri? _trusted;
    private readonly HttpClient _client;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public HttpFetcher(HtmlNetworkOptions options, Uri? trustedOrigin)
    {
        _options = options;
        _trusted = trustedOrigin;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromSeconds(30),
            ConnectTimeout = options.RequestTimeout,
            ConnectCallback = ConnectAsync,
        };
        _client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _client.Dispose();

    public Result Fetch(Uri url, long maxBytes, CancellationToken ct)
    {
        Uri current = url;
        for (int hop = 0; ; hop++)
        {
            ct.ThrowIfCancellationRequested();
            if (current.Scheme != Uri.UriSchemeHttp && current.Scheme != Uri.UriSchemeHttps)
            {
                return Fail(current, RefusalKind.Policy, "only http and https are fetched");
            }

            if (current.UserInfo.Length > 0)
            {
                return Fail(current, RefusalKind.Policy, "addresses with credentials are refused");
            }

            TimeSpan left = _options.TotalTimeout - _clock.Elapsed;
            if (left <= TimeSpan.Zero)
            {
                return Fail(current, RefusalKind.Failed, "the time allowed for all requests (" + _options.TotalTimeout.TotalSeconds + " s) is used up");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(left < _options.RequestTimeout ? left : _options.RequestTimeout);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.TryAddWithoutValidation("User-Agent", _options.UserAgent);
                request.Headers.TryAddWithoutValidation("Accept", "*/*");
                using HttpResponseMessage response = _client.Send(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                int status = (int)response.StatusCode;
                if (status is 301 or 302 or 303 or 307 or 308)
                {
                    if (hop >= _options.MaxRedirects)
                    {
                        return Fail(current, RefusalKind.Failed, "more than " + _options.MaxRedirects + " redirects");
                    }

                    Uri? location = response.Headers.Location;
                    if (location is null)
                    {
                        return Fail(current, RefusalKind.Failed, "a redirect without a location");
                    }

                    current = location.IsAbsoluteUri ? location : new Uri(current, location);
                    continue;
                }

                if (status < 200 || status > 299)
                {
                    return Fail(current, RefusalKind.Failed, "the server answered " + status);
                }

                long? declared = response.Content.Headers.ContentLength;
                if (declared > maxBytes)
                {
                    return Fail(current, RefusalKind.TooLarge, "it is " + declared + " bytes, over the limit of " + maxBytes);
                }

                string? type = response.Content.Headers.ContentType?.ToString();
                using Stream body = response.Content.ReadAsStream(timeout.Token);
                using var ms = new MemoryStream();
                byte[] buffer = new byte[81920];
                int n;
                while ((n = body.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (ms.Length + n > maxBytes)
                    {
                        return Fail(current, RefusalKind.TooLarge, "it is over the limit of " + maxBytes + " bytes");
                    }

                    ms.Write(buffer, 0, n);
                }

                return new Result(ms.ToArray(), type, current, RefusalKind.None, string.Empty);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return Fail(current, RefusalKind.Failed, "it took longer than the time allowed");
            }
            catch (HttpRequestException e)
            {
                for (Exception? x = e; x is not null; x = x.InnerException)
                {
                    if (x is AddressRefusedException)
                    {
                        return Fail(current, RefusalKind.Policy, x.Message);
                    }
                }

                return Fail(current, RefusalKind.Failed, e.InnerException?.Message ?? e.Message);
            }
            catch (IOException e)
            {
                return Fail(current, RefusalKind.Failed, e.Message);
            }
        }
    }

    private static Result Fail(Uri uri, RefusalKind kind, string message) => new(null, null, uri, kind, message);

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken ct)
    {
        DnsEndPoint target = context.DnsEndPoint;
        bool trusted = _trusted is not null
            && string.Equals(_trusted.Host, target.Host, StringComparison.OrdinalIgnoreCase)
            && _trusted.Port == target.Port;
        IPAddress[] addresses = await Dns.GetHostAddressesAsync(target.Host, ct).ConfigureAwait(false);
        if (addresses.Length == 0)
        {
            throw new IOException("the name '" + target.Host + "' did not resolve");
        }

        // Every answer must be allowed: one that is not means the name points somewhere the caller did not agree to, whichever address
        // a connection would have picked.
        if (!trusted && !_options.AllowPrivateAddresses)
        {
            foreach (IPAddress a in addresses)
            {
                if (!IsPublic(a))
                {
                    throw new AddressRefusedException("the address " + a + " of '" + target.Host + "' is not a public address (set AllowPrivateAddresses to allow it)");
                }
            }
        }

        Exception? last = null;
        foreach (IPAddress a in addresses)
        {
            var socket = new Socket(a.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(a, target.Port), ct).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException e)
            {
                socket.Dispose();
                last = e;
            }
        }

        throw new IOException("could not connect to '" + target.Host + "'", last);
    }

    /// <summary>True for an address on the public internet: not loopback, link-local, private, shared, documentation, multicast or unspecified (RFC 6890 and RFC 4291).</summary>
    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        Span<byte> b = stackalloc byte[16];
        if (!address.TryWriteBytes(b, out int len))
        {
            return false;
        }

        if (len == 4)
        {
            return IsPublicV4(b[0], b[1], b[2]);
        }

        // ::, ::1 and the IPv4-compatible range ::/96 (RFC 4291 2.5.5.1, deprecated, and the address inside is checked).
        bool zeros96 = true;
        for (int i = 0; i < 12; i++)
        {
            zeros96 &= b[i] == 0;
        }

        if (zeros96)
        {
            return b[12] != 0 || b[13] != 0 || b[14] != 0 || b[15] > 1 ? IsPublicV4(b[12], b[13], b[14]) : false;
        }

        // 64:ff9b::/96 (RFC 6052 NAT64) carries an IPv4 address in the last four bytes.
        if (b[0] == 0 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b)
        {
            bool rest = true;
            for (int i = 4; i < 12; i++)
            {
                rest &= b[i] == 0;
            }

            if (rest)
            {
                return IsPublicV4(b[12], b[13], b[14]);
            }
        }

        // 2002::/16 (6to4) carries one in bytes 2..5.
        if (b[0] == 0x20 && b[1] == 0x02)
        {
            return IsPublicV4(b[2], b[3], b[4]);
        }

        if ((b[0] & 0xFE) == 0xFC)
        {
            return false; // fc00::/7 unique local
        }

        if (b[0] == 0xFE && (b[1] & 0xC0) is 0x80 or 0xC0)
        {
            return false; // fe80::/10 link-local and fec0::/10 site-local
        }

        if (b[0] == 0xFF)
        {
            return false; // multicast
        }

        if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8)
        {
            return false; // 2001:db8::/32 documentation
        }

        return true;
    }

    private static bool IsPublicV4(byte a, byte b, byte c)
    {
        return a switch
        {
            0 or 10 or 127 => false,
            100 => b < 64 || b > 127,
            169 => b != 254,
            172 => b < 16 || b > 31,
            192 => !((b == 168) || (b == 0 && c is 0 or 2)),
            198 => !(b is 18 or 19) && !(b == 51 && c == 100),
            203 => !(b == 0 && c == 113),
            >= 224 => false,
            _ => true,
        };
    }
}
