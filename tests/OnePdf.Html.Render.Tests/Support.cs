using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using OnePdf;

namespace OnePdf.Html.Render.Tests;

internal static class Support
{
    /// <summary>A 1 x 1 PNG.</summary>
    public static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public static string NewDir()
    {
        string dir = Path.Combine(Environment.GetEnvironmentVariable("TMPDIR") ?? Path.GetTempPath(), "html-render-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Opens the PDF for reading back.</summary>
    public static PdfDocument Open(byte[] pdf) => PdfDocument.Open(pdf);

    public static string Text(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        return string.Join("\n", doc.Pages.Select(static p => p.ExtractText().Text));
    }

    public static string PageText(byte[] pdf, int index)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        return doc.Pages[index].ExtractText().Text;
    }

    public static string Flat(string s) => string.Join(" ", s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Pages of lorem text, one forced page per section.</summary>
    public static string Sections(int count, string head = "")
    {
        var sb = new System.Text.StringBuilder("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Sections</title>" + head + "<style>section{break-after:page}</style></head><body>");
        for (int i = 1; i <= count; i++)
        {
            sb.Append("<section><h1>Section ").Append(i).Append("</h1><p>Body text of section ").Append(i).Append(".</p></section>");
        }

        return sb.Append("</body></html>").ToString();
    }

    public static List<string> VeraPdf(byte[] pdf, string flavour)
    {
        string? exe = Environment.GetEnvironmentVariable("ONEPDF_VERAPDF");
        if (exe is null || !File.Exists(exe))
        {
            Assert.Skip("veraPDF is not installed (set ONEPDF_VERAPDF to its launcher script).");
        }

        string dir = NewDir();
        string file = Path.Combine(dir, "doc.pdf");
        File.WriteAllBytes(file, pdf);
        try
        {
            var psi = new ProcessStartInfo(exe!) { RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = dir };
            psi.ArgumentList.Add("--flavour");
            psi.ArgumentList.Add(flavour);
            psi.ArgumentList.Add("--format");
            psi.ArgumentList.Add("xml");
            psi.ArgumentList.Add(file);
            psi.Environment["JAVA_OPTS"] = "-Xmx1g";
            using Process p = Process.Start(psi)!;
            Task<string> err = p.StandardError.ReadToEndAsync();
            string xml = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            _ = err.Result;
            var failures = new List<string>();
            if (!xml.Contains("isCompliant=\"true\"", StringComparison.Ordinal))
            {
                foreach (Match m in Regex.Matches(xml, "<rule [^>]*clause=\"([^\"]*)\"[^>]*testNumber=\"([^\"]*)\"[^>]*>\\s*<description>([^<]*)</description>"))
                {
                    failures.Add($"{m.Groups[1].Value}-{m.Groups[2].Value}: {m.Groups[3].Value}");
                }

                if (failures.Count == 0)
                {
                    failures.Add("not compliant: " + (xml.Length > 1200 ? xml[..1200] : xml));
                }
            }

            return failures;
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}

/// <summary>A tiny HTTP server on the loopback address, with a log of what was asked for.</summary>
internal sealed class TestServer : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly Dictionary<string, (string Type, byte[] Body)> _routes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _redirects = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _delays = new(StringComparer.Ordinal);
    private readonly Task _loop;

    public TestServer()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        Port = port;
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();
        _loop = Task.Run(Serve);
    }

    public int Port { get; }

    public string Base => $"http://127.0.0.1:{Port}";

    public List<string> Requests { get; } = [];

    public void Add(string path, string type, byte[] body)
    {
        lock (_routes)
        {
            _routes[path] = (type, body);
        }
    }

    public void Add(string path, string type, string body) => Add(path, type, System.Text.Encoding.UTF8.GetBytes(body));

    /// <summary>Makes the server wait before it answers <paramref name="path"/>.</summary>
    public void Delay(string path, int milliseconds)
    {
        lock (_routes)
        {
            _delays[path] = milliseconds;
        }
    }

    public void Redirect(string path, string target)
    {
        lock (_routes)
        {
            _redirects[path] = target;
        }
    }

    private async Task Serve()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            string path = ctx.Request.Url!.AbsolutePath;
            lock (Requests)
            {
                Requests.Add(path);
            }

            (string Type, byte[] Body) route;
            string? redirect;
            int delay;
            lock (_routes)
            {
                _delays.TryGetValue(path, out delay);
                _routes.TryGetValue(path, out route);
                _redirects.TryGetValue(path, out redirect);
            }

            if (delay > 0)
            {
                await Task.Delay(delay).ConfigureAwait(false);
            }

            if (redirect is not null)
            {
                ctx.Response.StatusCode = 302;
                ctx.Response.RedirectLocation = redirect;
            }
            else if (route.Body is null)
            {
                ctx.Response.StatusCode = 404;
            }
            else
            {
                ctx.Response.ContentType = route.Type;
                ctx.Response.ContentLength64 = route.Body.Length;
                await ctx.Response.OutputStream.WriteAsync(route.Body).ConfigureAwait(false);
            }

            ctx.Response.Close();
        }
    }

    public int Count(string path)
    {
        lock (Requests)
        {
            return Requests.Count(r => r == path);
        }
    }

    public void Dispose()
    {
        _listener.Stop();
        _listener.Close();
        _loop.Wait(2000);
    }
}
