using System.Diagnostics;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OnePdf.Html.Eval;

/// <summary>
/// One headless Chrome, driven over the DevTools protocol with nothing but the framework's web socket. It loads a local HTML file,
/// reports the boxes and text of page elements and takes screenshots of exact regions. Chrome is a black box: the same browser
/// judges every converter's output.
/// </summary>
internal sealed class ChromeSession : IDisposable
{
    private readonly Process _process;
    private readonly ClientWebSocket _socket = new();
    private readonly string _profile;
    private int _nextId;
    private bool _loaded;

    private ChromeSession(Process process, string profile)
    {
        _process = process;
        _profile = profile;
    }

    internal string Version { get; private set; } = "";

    internal static ChromeSession Start(string chromePath, string scratch)
    {
        string profile = Path.Combine(scratch, "chrome-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        var psi = new ProcessStartInfo(chromePath)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (string a in new[]
        {
            "--headless=new", "--no-sandbox", "--disable-gpu", "--remote-debugging-port=0", "--user-data-dir=" + profile,
            "--hide-scrollbars", "--no-first-run", "--disable-extensions", "--disable-background-networking",
            "--font-render-hinting=none", "--disable-lcd-text", "--force-color-profile=srgb", "--disable-dev-shm-usage",
            "--allow-file-access-from-files", "about:blank",
        })
        {
            psi.ArgumentList.Add(a);
        }

        Process p = Process.Start(psi) ?? throw new InvalidOperationException("could not start Chrome");
        var ready = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is { } line && line.Contains("DevTools listening on ", StringComparison.Ordinal))
            {
                ready.TrySetResult(line[(line.IndexOf("ws://", StringComparison.Ordinal))..].Trim());
            }
        };
        p.OutputDataReceived += (_, _) => { };
        p.BeginErrorReadLine();
        p.BeginOutputReadLine();
        var session = new ChromeSession(p, profile);
        try
        {
            if (!ready.Task.Wait(TimeSpan.FromSeconds(30)))
            {
                throw new InvalidOperationException("Chrome did not report a DevTools address within 30 s");
            }

            Uri browser = new(ready.Task.Result);
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            string version = http.GetStringAsync(new Uri($"http://127.0.0.1:{browser.Port}/json/version")).GetAwaiter().GetResult();
            session.Version = JsonNode.Parse(version)?["Browser"]?.GetValue<string>() ?? "Chrome";
            using var req = new HttpRequestMessage(HttpMethod.Put, new Uri($"http://127.0.0.1:{browser.Port}/json/new?about:blank"));
            string target = http.Send(req).Content.ReadAsStringAsync().GetAwaiter().GetResult();
            string pageWs = JsonNode.Parse(target)?["webSocketDebuggerUrl"]?.GetValue<string>() ?? throw new InvalidOperationException("no page target");
            session._socket.ConnectAsync(new Uri(pageWs), CancellationToken.None).GetAwaiter().GetResult();
            session.Call("Page.enable");
            session.Call("Runtime.enable");
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    internal JsonNode? Call(string method, JsonObject? args = null, int timeoutSeconds = 120)
    {
        int id = ++_nextId;
        var msg = new JsonObject { ["id"] = id, ["method"] = method, ["params"] = args ?? new JsonObject() };
        byte[] bytes = Encoding.UTF8.GetBytes(msg.ToJsonString());
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        _socket.SendAsync(bytes, WebSocketMessageType.Text, true, cts.Token).GetAwaiter().GetResult();
        while (true)
        {
            JsonNode reply = Receive(cts.Token);
            if (reply["method"]?.GetValue<string>() == "Page.loadEventFired")
            {
                _loaded = true;
            }

            if (reply["id"]?.GetValue<int>() == id)
            {
                if (reply["error"] is { } error)
                {
                    throw new InvalidOperationException($"{method}: {error["message"]}");
                }

                return reply["result"];
            }
        }
    }

    private JsonNode Receive(CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[64 * 1024];
        WebSocketReceiveResult r;
        do
        {
            r = _socket.ReceiveAsync(buffer, ct).GetAwaiter().GetResult();
            if (r.MessageType == WebSocketMessageType.Close)
            {
                throw new InvalidOperationException("Chrome closed the connection");
            }

            ms.Write(buffer, 0, r.Count);
        }
        while (!r.EndOfMessage);
        return JsonNode.Parse(ms.ToArray(), documentOptions: new JsonDocumentOptions { MaxDepth = 4000 }) ?? throw new InvalidOperationException("empty message");
    }

    /// <summary>Opens a local file and waits for its load event and for web fonts.</summary>
    internal void Open(string path, int width = 1800, int height = 1400)
    {
        Call("Emulation.setDeviceMetricsOverride", new JsonObject { ["width"] = width, ["height"] = height, ["deviceScaleFactor"] = 1, ["mobile"] = false });
        _loaded = false;
        Call("Page.navigate", new JsonObject { ["url"] = new Uri(Path.GetFullPath(path)).AbsoluteUri });
        var sw = Stopwatch.StartNew();
        while (!_loaded && sw.Elapsed < TimeSpan.FromSeconds(120))
        {
            // The load event arrives as an event; any call lets the loop see it.
            Thread.Sleep(20);
            Call("Runtime.evaluate", new JsonObject { ["expression"] = "1" });
        }

        Evaluate("document.fonts ? document.fonts.ready.then(() => 1) : 1", awaitPromise: true);
    }

    internal string Evaluate(string expression, bool awaitPromise = false)
    {
        JsonNode? r = Call("Runtime.evaluate", new JsonObject { ["expression"] = expression, ["returnByValue"] = true, ["awaitPromise"] = awaitPromise });
        if (r?["exceptionDetails"] is { } ex)
        {
            throw new InvalidOperationException("script error: " + ex["text"] + " " + ex["exception"]?["description"]);
        }

        JsonNode? value = r?["result"]?["value"];
        return value is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : value?.ToJsonString() ?? "";
    }

    internal byte[] Screenshot(double x, double y, double w, double h, double scale)
    {
        JsonNode? r = Call("Page.captureScreenshot", new JsonObject
        {
            ["format"] = "png",
            ["captureBeyondViewport"] = true,
            ["fromSurface"] = true,
            ["clip"] = new JsonObject { ["x"] = x, ["y"] = y, ["width"] = w, ["height"] = h, ["scale"] = scale },
        });
        return Convert.FromBase64String(r?["data"]?.GetValue<string>() ?? throw new InvalidOperationException("no screenshot data"));
    }

    public void Dispose()
    {
        try
        {
            _socket.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            if (!_process.HasExited)
            {
                _process.Kill(entireProcessTree: true);
                _process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
        }

        _process.Dispose();
        try
        {
            Directory.Delete(_profile, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}
