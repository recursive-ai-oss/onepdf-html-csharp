using OnePdf;

namespace OnePdf.Html.Render.Tests;

public class ResourceTests
{
    private const string Page = "<!DOCTYPE html><html lang=\"en\"><head><title>R</title><link rel=\"stylesheet\" href=\"style.css\"></head><body><p>Styled text</p><img src=\"logo.png\" width=\"40\" height=\"40\" alt=\"Logo\"></body></html>";

    private static int ImageCount(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        PdfDictionary? xobjects = doc.Pages[0].Resources.GetDictionary("XObject");
        if (xobjects is null)
        {
            return 0;
        }

        int n = 0;
        foreach (string key in xobjects.Keys)
        {
            if (xobjects.Get(key) is PdfStream s && s.Dictionary.GetName("Subtype") == "Image")
            {
                n++;
            }
        }

        return n;
    }

    private static string Folder(out string index)
    {
        string dir = Support.NewDir();
        Directory.CreateDirectory(Path.Combine(dir, "site"));
        File.WriteAllText(Path.Combine(dir, "site", "style.css"), "p { font-size: 40px; color: #00f }");
        File.WriteAllBytes(Path.Combine(dir, "site", "logo.png"), Support.Png);
        index = Path.Combine(dir, "site", "index.html");
        File.WriteAllText(index, Page);
        return dir;
    }

    private static double WordHeight(byte[] pdf)
    {
        using PdfDocument doc = PdfDocument.Open(pdf);
        PdfRectangle b = doc.Pages[0].ExtractText().Words.First(w => w.Text == "Styled").Bounds;
        return b.Top - b.Bottom;
    }

    [Fact]
    public void RelativeStylesheetAndImageLoadFromTheInputsFolder()
    {
        string dir = Folder(out string index);
        try
        {
            HtmlToPdfResult r = new HtmlToPdfConverter().Convert(HtmlSource.FromFile(index));
            Assert.Equal(1, ImageCount(r.Bytes!));
            Assert.True(WordHeight(r.Bytes!) > 25, "the style sheet applies");
            Assert.DoesNotContain(r.Diagnostics, static d => d.Code.StartsWith("resource", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void StringInputWithAFolderReadsFromIt()
    {
        string dir = Folder(out _);
        try
        {
            byte[] pdf = HtmlToPdf.ConvertHtml(Page, rootDirectory: Path.Combine(dir, "site"));
            Assert.Equal(1, ImageCount(pdf));
            Assert.True(WordHeight(pdf) > 25);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void StringInputWithoutAFolderReadsNoFiles()
    {
        HtmlToPdfResult r = new HtmlToPdfConverter().Convert(HtmlSource.FromHtml(Page));
        Assert.Equal(0, ImageCount(r.Bytes!));
        Assert.Contains(r.Diagnostics, static d => d.Code == "resource-refused");
    }

    [Fact]
    public void ReferencesOutsideTheRootAreRefused()
    {
        string dir = Folder(out string index);
        try
        {
            File.WriteAllText(Path.Combine(dir, "secret.css"), "p { font-size: 40px }");
            File.WriteAllBytes(Path.Combine(dir, "secret.png"), Support.Png);
            File.WriteAllBytes(Path.Combine(dir, "secret2.png"), Support.Png);
            string html = "<!DOCTYPE html><html lang=\"en\"><head><title>R</title><link rel=\"stylesheet\" href=\"../secret.css\"></head><body><p>Styled text</p><img src=\"../secret.png\" width=\"40\" height=\"40\" alt=\"x\"><img src=\"" + new Uri(Path.Combine(dir, "secret2.png")).AbsoluteUri + "\" width=\"40\" height=\"40\" alt=\"y\"></body></html>";
            File.WriteAllText(index, html);
            HtmlToPdfResult r = new HtmlToPdfConverter().Convert(HtmlSource.FromFile(index));
            Assert.Equal(0, ImageCount(r.Bytes!));
            Assert.True(WordHeight(r.Bytes!) < 25, "the outside style sheet is not applied");
            Assert.True(r.Diagnostics.Count(static d => d.Code == "resource-refused") == 3, string.Join(" | ", r.Diagnostics));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ALinkInsideTheRootThatPointsOutsideIsRefused()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        string dir = Folder(out string index);
        try
        {
            string outside = Path.Combine(dir, "outside");
            Directory.CreateDirectory(outside);
            File.WriteAllBytes(Path.Combine(outside, "secret.png"), Support.Png);
            File.CreateSymbolicLink(Path.Combine(dir, "site", "evil.png"), Path.Combine(outside, "secret.png"));
            Directory.CreateSymbolicLink(Path.Combine(dir, "site", "evildir"), outside);
            File.WriteAllText(index, "<html lang=\"en\"><head><title>R</title></head><body><img src=\"evil.png\" width=\"40\" height=\"40\"><img src=\"evildir/secret.png\" width=\"40\" height=\"40\"></body></html>");
            HtmlToPdfResult r = new HtmlToPdfConverter().Convert(HtmlSource.FromFile(index));
            Assert.Equal(0, ImageCount(r.Bytes!));
            Assert.Equal(2, r.Diagnostics.Count(static d => d.Code == "resource-refused"));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ARootOtherThanTheFilesFolderIsHonoured()
    {
        string dir = Folder(out string index);
        try
        {
            File.WriteAllText(Path.Combine(dir, "style.css"), "p { font-size: 40px }");
            File.WriteAllText(index, "<html lang=\"en\"><head><title>R</title><link rel=\"stylesheet\" href=\"../style.css\"></head><body><p>Styled text</p></body></html>");
            Assert.True(WordHeight(new HtmlToPdfConverter().Convert(HtmlSource.FromFile(index, dir)).Bytes!) > 25);
            Assert.True(WordHeight(new HtmlToPdfConverter().Convert(HtmlSource.FromFile(index)).Bytes!) < 25);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void DataUrlsAndTheCallerHookWork()
    {
        string data = "data:image/png;base64," + Convert.ToBase64String(Support.Png);
        string html = "<html lang=\"en\"><head><title>R</title></head><body><img src=\"" + data + "\" width=\"40\" height=\"40\"><img src=\"mem://logo\" width=\"40\" height=\"40\"></body></html>";
        var options = new HtmlToPdfOptions { Resources = a => a == "mem://logo" ? Support.Png : null };
        Assert.Equal(2, ImageCount(HtmlToPdf.ConvertHtml(html, options)));
    }

    [Fact]
    public void OversizeResourcesAreSkippedWithADiagnostic()
    {
        string dir = Folder(out string index);
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "site", "logo.png"), new byte[5000].Concat(Support.Png).ToArray());
            var options = new HtmlToPdfOptions { Limits = new HtmlResourceLimits { MaxResourceBytes = 1000 } };
            HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromFile(index));
            Assert.Equal(0, ImageCount(r.Bytes!));
            Assert.Contains(r.Diagnostics, static d => d.Code == "resource-limit");
            Assert.True(WordHeight(r.Bytes!) > 25, "the small style sheet still loads");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TooManyResourcesAreSkipped()
    {
        string dir = Support.NewDir();
        try
        {
            var sb = new System.Text.StringBuilder("<html lang=\"en\"><head><title>R</title></head><body>");
            for (int i = 0; i < 10; i++)
            {
                File.WriteAllBytes(Path.Combine(dir, $"i{i}.png"), Support.Png);
                sb.Append($"<img src=\"i{i}.png\" width=\"10\" height=\"10\">");
            }

            File.WriteAllText(Path.Combine(dir, "index.html"), sb.Append("</body></html>").ToString());
            var options = new HtmlToPdfOptions { Limits = new HtmlResourceLimits { MaxResources = 4 } };
            HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromFile(Path.Combine(dir, "index.html")));
            Assert.Equal(4, ImageCount(r.Bytes!));
            Assert.Single(r.Diagnostics, static d => d.Code == "resource-limit");

            options = new HtmlToPdfOptions { Limits = new HtmlResourceLimits { MaxTotalBytes = Support.Png.Length * 3L } };
            r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromFile(Path.Combine(dir, "index.html")));
            Assert.Equal(3, ImageCount(r.Bytes!));
            Assert.Contains(r.Diagnostics, static d => d.Code == "resource-limit");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void InputOverTheLimitIsRefused()
    {
        var options = new HtmlToPdfOptions { Limits = new HtmlResourceLimits { MaxInputBytes = 100 } };
        var e = Assert.Throws<HtmlToPdfException>(() => HtmlToPdf.ConvertHtml(new string('x', 200), options));
        Assert.Equal(HtmlToPdfFailure.Input, e.Failure);
        string dir = Support.NewDir();
        try
        {
            string file = Path.Combine(dir, "big.html");
            File.WriteAllText(file, new string('x', 200));
            Assert.Equal(HtmlToPdfFailure.Input, Assert.Throws<HtmlToPdfException>(() => HtmlToPdf.ConvertFile(file, options)).Failure);
            Assert.Equal(HtmlToPdfFailure.Input, Assert.Throws<HtmlToPdfException>(() => HtmlToPdf.ConvertFile(Path.Combine(dir, "missing.html"))).Failure);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void EncodingIsDetectedForBytesAndFiles()
    {
        byte[] latin1 = System.Text.Encoding.Latin1.GetBytes("<html lang=\"fr\"><head><meta charset=\"iso-8859-1\"><title>T</title></head><body><p>caf\u00e9 cr\u00e8me</p></body></html>");
        byte[] pdf = new HtmlToPdfConverter().Convert(HtmlSource.FromBytes(latin1)).Bytes!;
        Assert.Contains("caf\u00e9 cr\u00e8me", Support.Flat(Support.Text(pdf)), StringComparison.Ordinal);
        using var ms = new MemoryStream(latin1);
        pdf = HtmlToPdf.ConvertStream(ms);
        Assert.Contains("caf\u00e9", Support.Text(pdf), StringComparison.Ordinal);
    }
}

public class NetworkTests
{
    private static TestServer Site()
    {
        var s = new TestServer();
        s.Add("/index.html", "text/html; charset=utf-8", "<!DOCTYPE html><html lang=\"en\"><head><title>Remote</title><link rel=\"stylesheet\" href=\"/s.css\"></head><body><p>Remote text</p><img src=\"/logo.png\" width=\"30\" height=\"30\"></body></html>");
        s.Add("/s.css", "text/css", "p { font-size: 40px }");
        s.Add("/logo.png", "image/png", Support.Png);
        return s;
    }

    private static HtmlToPdfOptions Network(bool enabled = false, bool privateOk = false) =>
        new() { Network = new HtmlNetworkOptions { Enabled = enabled, AllowPrivateAddresses = privateOk, RequestTimeout = TimeSpan.FromSeconds(5) } };

    private const string Remote = "<html lang=\"en\"><head><title>R</title></head><body><p>Local</p><img src=\"{0}/logo.png\" width=\"30\" height=\"30\"></body></html>";

    [Fact]
    public void NothingIsFetchedWithTheNetworkOff()
    {
        using TestServer s = Site();
        HtmlToPdfResult r = new HtmlToPdfConverter(Network()).Convert(HtmlSource.FromHtml(Remote.Replace("{0}", s.Base, StringComparison.Ordinal)));
        Assert.Empty(s.Requests);
        Assert.Contains(r.Diagnostics, static d => d.Code == "resource-refused");
    }

    [Fact]
    public void LoopbackIsRefusedWhenTheNetworkIsOnUnlessAllowed()
    {
        using TestServer s = Site();
        HtmlToPdfResult r = new HtmlToPdfConverter(Network(enabled: true)).Convert(HtmlSource.FromHtml(Remote.Replace("{0}", s.Base, StringComparison.Ordinal)));
        Assert.Empty(s.Requests);
        Assert.Contains(r.Diagnostics, static d => d.Code == "resource-refused" && d.Message.Contains("not a public address", StringComparison.Ordinal));

        r = new HtmlToPdfConverter(Network(enabled: true, privateOk: true)).Convert(HtmlSource.FromHtml(Remote.Replace("{0}", s.Base, StringComparison.Ordinal)));
        Assert.Equal(1, s.Count("/logo.png"));
        Assert.DoesNotContain(r.Diagnostics, static d => d.Code.StartsWith("resource", StringComparison.Ordinal));
    }

    [Fact]
    public void AUrlInputFetchesThePageAndItsResourcesFromItsOwnHost()
    {
        using TestServer s = Site();
        HtmlToPdfResult r = new HtmlToPdfConverter(Network()).Convert(HtmlSource.FromUrl(s.Base + "/index.html"));
        Assert.Equal(1, s.Count("/index.html"));
        Assert.Equal(1, s.Count("/s.css"));
        Assert.Equal(1, s.Count("/logo.png"));
        Assert.Contains("Remote text", Support.Text(r.Bytes!), StringComparison.Ordinal);
        Assert.Equal("Remote", r.Title);
        using PdfDocument doc = Support.Open(r.Bytes!);
        PdfRectangle b = doc.Pages[0].ExtractText().Words.First(w => w.Text == "Remote").Bounds;
        Assert.True(b.Top - b.Bottom > 25, "the fetched style sheet applies");
    }

    [Fact]
    public void AUrlInputDoesNotReadFilesOrOtherPrivateHosts()
    {
        using TestServer other = Site();
        using TestServer s = new();
        s.Add("/index.html", "text/html", "<html lang=\"en\"><head><title>R</title></head><body><p>x</p><img src=\"file:///etc/hostname\"><img src=\"" + other.Base + "/logo.png\"></body></html>");
        HtmlToPdfResult r = new HtmlToPdfConverter(Network()).Convert(HtmlSource.FromUrl(s.Base + "/index.html"));
        Assert.Empty(other.Requests);
        Assert.Equal(2, r.Diagnostics.Count(static d => d.Code == "resource-refused"));
    }

    [Fact]
    public void RedirectsAreFollowedAndBounded()
    {
        using TestServer s = Site();
        s.Redirect("/start", "/index.html");
        Assert.Contains("Remote text", Support.Text(new HtmlToPdfConverter(Network()).Convert(HtmlSource.FromUrl(s.Base + "/start")).Bytes!), StringComparison.Ordinal);

        s.Redirect("/loop", "/loop");
        var e = Assert.Throws<HtmlToPdfException>(() => new HtmlToPdfConverter(Network()).Convert(HtmlSource.FromUrl(s.Base + "/loop")));
        Assert.Equal(HtmlToPdfFailure.Network, e.Failure);
        Assert.Contains("redirects", e.Message, StringComparison.Ordinal);
        Assert.InRange(s.Count("/loop"), 5, 7);
    }

    [Fact]
    public void ARedirectToAnotherPrivateHostIsRefused()
    {
        using TestServer other = Site();
        using TestServer s = new();
        s.Redirect("/go", other.Base + "/index.html");
        var e = Assert.Throws<HtmlToPdfException>(() => new HtmlToPdfConverter(Network()).Convert(HtmlSource.FromUrl(s.Base + "/go")));
        Assert.Equal(HtmlToPdfFailure.Network, e.Failure);
        Assert.Empty(other.Requests);
    }

    [Fact]
    public void ResponsesOverTheSizeLimitAreCutOff()
    {
        using TestServer s = new();
        s.Add("/index.html", "text/html", "<html lang=\"en\"><head><title>R</title></head><body><p>x</p><img src=\"/big.png\"></body></html>");
        s.Add("/big.png", "image/png", new byte[100_000]);
        var options = new HtmlToPdfOptions
        {
            Network = new HtmlNetworkOptions(),
            Limits = new HtmlResourceLimits { MaxResourceBytes = 10_000 },
        };
        HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromUrl(s.Base + "/index.html"));
        Assert.Contains(r.Diagnostics, static d => d.Code == "resource-missing" && d.Message.Contains("limit", StringComparison.Ordinal));

        var small = new HtmlToPdfOptions { Limits = new HtmlResourceLimits { MaxInputBytes = 20 } };
        var e = Assert.Throws<HtmlToPdfException>(() => new HtmlToPdfConverter(small).Convert(HtmlSource.FromUrl(s.Base + "/index.html")));
        Assert.Equal(HtmlToPdfFailure.Input, e.Failure);
    }

    [Fact]
    public void ASlowResourceTimesOut()
    {
        using TestServer s = new();
        s.Add("/index.html", "text/html", "<html lang=\"en\"><head><title>R</title></head><body><p>x</p><img src=\"/slow.png\"></body></html>");
        s.Add("/slow.png", "image/png", Support.Png);
        s.Delay("/slow.png", 60_000);
        var options = new HtmlToPdfOptions { Network = new HtmlNetworkOptions { RequestTimeout = TimeSpan.FromSeconds(5) } }; // long enough for a loaded machine to fetch the page itself
        var clock = System.Diagnostics.Stopwatch.StartNew();
        HtmlToPdfResult r = new HtmlToPdfConverter(options).Convert(HtmlSource.FromUrl(s.Base + "/index.html"));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(50), "the conversion did not wait for the slow resource");
        Assert.Contains(r.Diagnostics, static d => d.Code == "resource-missing" && d.Message.Contains("longer than the time allowed", StringComparison.Ordinal));
    }

    [Fact]
    public void NotFoundPageFails()
    {
        using TestServer s = new();
        var e = Assert.Throws<HtmlToPdfException>(() => new HtmlToPdfConverter().Convert(HtmlSource.FromUrl(s.Base + "/nope.html")));
        Assert.Equal(HtmlToPdfFailure.Network, e.Failure);
        Assert.Contains("404", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyHttpUrlsAreAccepted()
    {
        Assert.Throws<ArgumentException>(() => HtmlSource.FromUrl("file:///etc/passwd"));
        Assert.Throws<ArgumentException>(() => HtmlSource.FromUrl("ftp://example.com/x.html"));
        Assert.Throws<ArgumentException>(() => HtmlSource.FromUrl("http://user:pw@example.com/"));
        Assert.Throws<ArgumentException>(() => HtmlSource.FromUrl("relative.html"));
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.16.0.1", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("8.8.8.8", true)]
    [InlineData("93.184.216.34", true)]
    [InlineData("::1", false)]
    [InlineData("::", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("64:ff9b::7f00:1", false)]
    [InlineData("2606:4700:4700::1111", true)]
    public void AddressClassification(string address, bool isPublic) =>
        Assert.Equal(isPublic, HttpFetcher.IsPublic(System.Net.IPAddress.Parse(address)));
}

public class HostileInputTests
{
    [Fact]
    public void VeryDeepNestingEndsInAResultOrATypedError()
    {
        string html = "<html lang=\"en\"><head><title>D</title></head><body>" + string.Concat(Enumerable.Repeat("<div>", 200_000)) + "deep";
        try
        {
            byte[] pdf = HtmlToPdf.ConvertHtml(html);
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4), StringComparison.Ordinal);
        }
        catch (HtmlToPdfException)
        {
        }
    }

    [Fact]
    public void ScriptsAreNeverRunAndTheirTextIsNotShown()
    {
        string html = "<html lang=\"en\"><head><title>S</title><script>document.title='changed'</script></head><body><p>safe</p><script src=\"http://127.0.0.1:1/x.js\"></script><noscript>fallback</noscript><script>alert(1)</script></body></html>";
        byte[] pdf = HtmlToPdf.ConvertHtml(html);
        using PdfDocument doc = Support.Open(pdf);
        Assert.Equal("S", doc.Info.Title);
        string text = Support.Flat(Support.Text(pdf));
        Assert.Contains("safe", text, StringComparison.Ordinal);
        Assert.DoesNotContain("alert", text, StringComparison.Ordinal);
        Assert.DoesNotContain("changed", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEmptyDocumentStillMakesAPage()
    {
        using PdfDocument doc = Support.Open(HtmlToPdf.ConvertHtml(""));
        Assert.Single(doc.Pages);
    }
}

public class BatchTests
{
    [Fact]
    public void ABatchGivesTheBytesOfOneByOneConversion()
    {
        var sources = new List<HtmlSource>();
        for (int i = 1; i <= 9; i++)
        {
            sources.Add(HtmlSource.FromHtml(Support.Sections(i % 3 + 1, "<meta name=\"author\" content=\"A" + i + "\">")));
        }

        var options = new HtmlToPdfOptions { Footer = HtmlHeaderFooter.PageXOfY(), MaxDegreeOfParallelism = 4 };
        IReadOnlyList<HtmlToPdfBatchItem> batch = HtmlToPdf.ConvertAll(sources, options);
        Assert.Equal(9, batch.Count);
        for (int i = 0; i < 9; i++)
        {
            Assert.True(batch[i].Succeeded);
            Assert.Equal(i, batch[i].Index);
            Assert.Equal(HtmlToPdf.Convert(sources[i], options), batch[i].Result!.Bytes);
        }
    }

    [Fact]
    public void AFailingInputDoesNotStopTheOthers()
    {
        string dir = Support.NewDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.html"), Support.Sections(1));
            File.WriteAllText(Path.Combine(dir, "b.html"), Support.Sections(2));
            string[] inputs = [Path.Combine(dir, "a.html"), Path.Combine(dir, "missing.html"), Path.Combine(dir, "b.html")];
            string output = Path.Combine(dir, "out");
            IReadOnlyList<HtmlToPdfBatchItem> items = HtmlToPdf.ConvertFiles(inputs, output);
            Assert.True(items[0].Succeeded);
            Assert.False(items[1].Succeeded);
            Assert.IsType<HtmlToPdfException>(items[1].Error);
            Assert.True(items[2].Succeeded);
            Assert.Equal(["a.pdf", "b.pdf"], Directory.GetFiles(output).Select(Path.GetFileName).OrderBy(static n => n, StringComparer.Ordinal).ToArray());
            Assert.Equal(2, items[2].Result!.PageCount);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void SameNamedInputsGetDistinctOutputs()
    {
        string dir = Support.NewDir();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "x"));
            Directory.CreateDirectory(Path.Combine(dir, "y"));
            File.WriteAllText(Path.Combine(dir, "x", "doc.html"), Support.Sections(1));
            File.WriteAllText(Path.Combine(dir, "y", "doc.html"), Support.Sections(2));
            IReadOnlyList<HtmlToPdfBatchItem> items = HtmlToPdf.ConvertFiles([Path.Combine(dir, "x", "doc.html"), Path.Combine(dir, "y", "doc.html")], Path.Combine(dir, "out"));
            Assert.EndsWith("doc.pdf", items[0].OutputPath, StringComparison.Ordinal);
            Assert.EndsWith("doc-2.pdf", items[1].OutputPath, StringComparison.Ordinal);
            Assert.All(items, static i => Assert.True(File.Exists(i.OutputPath)));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void CancellationStopsTheConversion()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => HtmlToPdf.ConvertHtml(Support.Sections(50), cancellationToken: cts.Token));
    }

    [Fact]
    public async Task AsyncAndStreamAndFileOutputsMatch()
    {
        string html = Support.Sections(2);
        byte[] direct = HtmlToPdf.ConvertHtml(html);
        byte[] async = await HtmlToPdf.ConvertAsync(HtmlSource.FromHtml(html));
        using var ms = new MemoryStream();
        HtmlToPdf.ConvertHtml(html, ms);
        Assert.Equal(direct, async);
        Assert.Equal(direct, ms.ToArray());

        string dir = Support.NewDir();
        try
        {
            string target = Path.Combine(dir, "o.pdf");
            HtmlToPdfResult r = new HtmlToPdfConverter().Convert(HtmlSource.FromHtml(html), target);
            Assert.Equal(direct, File.ReadAllBytes(target));
            Assert.Null(r.Bytes);
            Assert.Equal(2, r.PageCount);
            Assert.Equal([target], Directory.GetFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void AFailedFileConversionLeavesNothingBehind()
    {
        string dir = Support.NewDir();
        try
        {
            string target = Path.Combine(dir, "o.pdf");
            Assert.Throws<HtmlToPdfException>(() => HtmlToPdf.ConvertFile(Path.Combine(dir, "missing.html"), target));
            Assert.Empty(Directory.GetFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
