using System.Globalization;
using OnePdf.Html.Render;

namespace OnePdf.Html.Tool;

/// <summary>The HTML to PDF direction: <c>onepdf-html to-pdf</c>, or any HTML file, URL or standard input.</summary>
internal sealed class ToPdfCommand : IConversionCommand
{
    public string Name => "to-pdf";

    public string Usage =>
        """
          onepdf-html to-pdf <input.html|URL|-> [-o <output.pdf|dir|->] [options]
              Converts HTML (a file, an http(s) URL or standard input) to a tagged PDF. Several input files need -o <directory>.
              Page:      --page-size A4|A3|A5|B5|Letter|Legal|Tabloid|<W>x<H>[mm|cm|in|pt|px]   --landscape  --portrait
                         --margin <len>  --margins <top,right,bottom,left>        (lengths take mm, cm, in, pt or px; default px)
              Running:   --header <text> --header-left <text> --header-right <text>   --footer <text> --footer-left <text> --footer-right <text>
                         --page-numbers (footer "Page N of M")   --header-style <css>  --footer-style <css>
                         --header-html <file> --footer-html <file>   (an HTML template across the page area; images load like the document's)
                         In a text, <span class="pageNumber"></span>, <span class="totalPages"></span> and <span class="title"></span> are replaced.
              Output:    --links web|internal|all|none (default web)  --no-outline  --no-tags  --profile ua1|a2a|a2a-ua1
                         --title <t> --author <a> --subject <s> --keywords <k> --language <bcp47>  --date <ISO 8601>  --no-compress
              Resources: --root <dir> (where relative files may be read; default the input's folder)
                         --network (allow http/https resources)  --allow-private (allow loopback and private addresses)  --timeout <seconds>
                         --max-resource-mb <n>  --max-resources <n>
              Other:     -j <n> parallel conversions for several inputs   -v list diagnostics   -q quiet
        """;

    public bool Accepts(string input, ReadOnlySpan<byte> head)
    {
        if (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || input.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string ext = Path.GetExtension(input);
        if (ext.Equals(".html", StringComparison.OrdinalIgnoreCase) || ext.Equals(".htm", StringComparison.OrdinalIgnoreCase) || ext.Equals(".xhtml", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Standard input or an unnamed file: anything that is not a PDF is taken to be HTML.
        return input == "-" && !head.StartsWith("%PDF"u8);
    }

    public int Run(string[] args, CliIo io)
    {
        var inputs = new List<string>();
        string? output = null;
        string? root = null;
        bool verbose = false;
        bool quiet = false;
        int parallel = 0;
        HtmlPageSize? size = null;
        HtmlPageOrientation? orientation = null;
        HtmlMargins? margins = null;
        string?[] header = new string?[3];
        string?[] footer = new string?[3];
        string? headerHtml = null;
        string? footerHtml = null;
        string? headerStyle = null;
        string? footerStyle = null;
        bool pageNumbers = false;
        var links = HtmlLinkPolicy.Web;
        bool outline = true;
        bool tagged = true;
        bool compress = true;
        var profile = HtmlPdfProfile.None;
        string? title = null, author = null, subject = null, keywords = null, language = null;
        DateTimeOffset? date = null;
        bool network = false, allowPrivate = false;
        double timeout = 15;
        long maxResourceMb = 32;
        int maxResources = 500;

        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                string Value() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} needs a value.");
                switch (a)
                {
                    case "-o":
                    case "--output":
                        output = Value();
                        break;
                    case "--root":
                        root = Value();
                        break;
                    case "--page-size":
                        size = ParseSize(Value());
                        break;
                    case "--landscape":
                        orientation = HtmlPageOrientation.Landscape;
                        break;
                    case "--portrait":
                        orientation = HtmlPageOrientation.Portrait;
                        break;
                    case "--margin":
                        margins = HtmlMargins.All(ParseLength(Value()));
                        break;
                    case "--margins":
                        string[] m = Value().Split(',');
                        if (m.Length != 4)
                        {
                            throw new ArgumentException("--margins needs four lengths: top,right,bottom,left.");
                        }

                        margins = new HtmlMargins(ParseLength(m[0]), ParseLength(m[1]), ParseLength(m[2]), ParseLength(m[3]));
                        break;
                    case "--header":
                        header[1] = Value();
                        break;
                    case "--header-left":
                        header[0] = Value();
                        break;
                    case "--header-right":
                        header[2] = Value();
                        break;
                    case "--footer":
                        footer[1] = Value();
                        break;
                    case "--footer-left":
                        footer[0] = Value();
                        break;
                    case "--footer-right":
                        footer[2] = Value();
                        break;
                    case "--page-numbers":
                        pageNumbers = true;
                        break;
                    case "--header-html":
                        headerHtml = ReadTemplate(Value());
                        break;
                    case "--footer-html":
                        footerHtml = ReadTemplate(Value());
                        break;
                    case "--header-style":
                        headerStyle = Value();
                        break;
                    case "--footer-style":
                        footerStyle = Value();
                        break;
                    case "--links":
                        string l = Value();
                        links = l switch
                        {
                            "web" => HtmlLinkPolicy.Web,
                            "internal" => HtmlLinkPolicy.InternalOnly,
                            "all" => HtmlLinkPolicy.All,
                            "none" => HtmlLinkPolicy.None,
                            _ => throw new ArgumentException($"--links must be web, internal, all or none, not '{l}'."),
                        };
                        break;
                    case "--no-outline":
                        outline = false;
                        break;
                    case "--no-tags":
                        tagged = false;
                        break;
                    case "--no-compress":
                        compress = false;
                        break;
                    case "--profile":
                        string p = Value();
                        profile = p switch
                        {
                            "ua1" => HtmlPdfProfile.PdfUA1,
                            "a2a" => HtmlPdfProfile.PdfA2a,
                            "a2a-ua1" => HtmlPdfProfile.PdfA2aAndUA1,
                            _ => throw new ArgumentException($"--profile must be ua1, a2a or a2a-ua1, not '{p}'."),
                        };
                        break;
                    case "--title":
                        title = Value();
                        break;
                    case "--author":
                        author = Value();
                        break;
                    case "--subject":
                        subject = Value();
                        break;
                    case "--keywords":
                        keywords = Value();
                        break;
                    case "--language":
                        language = Value();
                        break;
                    case "--date":
                        date = DateTimeOffset.Parse(Value(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
                        break;
                    case "--network":
                        network = true;
                        break;
                    case "--allow-private":
                        allowPrivate = true;
                        break;
                    case "--timeout":
                        timeout = double.Parse(Value(), CultureInfo.InvariantCulture);
                        break;
                    case "--max-resource-mb":
                        maxResourceMb = long.Parse(Value(), CultureInfo.InvariantCulture);
                        break;
                    case "--max-resources":
                        maxResources = int.Parse(Value(), CultureInfo.InvariantCulture);
                        break;
                    case "-j":
                    case "--parallel":
                        parallel = int.Parse(Value(), CultureInfo.InvariantCulture);
                        break;
                    case "-v":
                    case "--verbose":
                        verbose = true;
                        break;
                    case "-q":
                    case "--quiet":
                        quiet = true;
                        break;
                    default:
                        if (a.Length > 1 && a[0] == '-')
                        {
                            throw new ArgumentException($"Unknown option {a}.");
                        }

                        inputs.Add(a);
                        break;
                }
            }

            if (inputs.Count == 0)
            {
                throw new ArgumentException("No input.");
            }

            if (pageNumbers)
            {
                footer[1] ??= HtmlHeaderFooter.PageXOfY().Center;
            }

            var options = new HtmlToPdfOptions
            {
                PageSize = size,
                Orientation = orientation,
                Margins = margins,
                Header = Running(header, headerHtml, headerStyle),
                Footer = Running(footer, footerHtml, footerStyle),
                Links = links,
                Outline = outline ? new HtmlOutlineOptions() : null,
                Tagged = tagged,
                Compress = compress,
                Profile = profile,
                Title = title,
                Author = author,
                Subject = subject,
                Keywords = keywords,
                Language = language,
                CreationDate = date,
                MaxDegreeOfParallelism = parallel,
                Network = new HtmlNetworkOptions { Enabled = network, AllowPrivateAddresses = allowPrivate, RequestTimeout = TimeSpan.FromSeconds(timeout), TotalTimeout = TimeSpan.FromSeconds(Math.Max(timeout * 4, 60)) },
                Limits = new HtmlResourceLimits { MaxResourceBytes = maxResourceMb << 20, MaxResources = maxResources },
            };
            return Convert(inputs, output, root, options, verbose, quiet, io);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            io.Err.WriteLine("onepdf-html: " + ex.Message);
            return 2;
        }
    }

    private static string ReadTemplate(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException("cannot read the template '" + path + "': " + ex.Message);
        }
    }

    private static HtmlHeaderFooter? Running(string?[] t, string? html, string? style)
    {
        if (!string.IsNullOrWhiteSpace(html))
        {
            return style is null ? new HtmlHeaderFooter { Html = html } : new HtmlHeaderFooter { Html = html, Style = style };
        }

        if (t.All(string.IsNullOrWhiteSpace))
        {
            return null;
        }

        return style is null
            ? new HtmlHeaderFooter { Left = t[0], Center = t[1], Right = t[2] }
            : new HtmlHeaderFooter { Left = t[0], Center = t[1], Right = t[2], Style = style };
    }

    private static int Convert(List<string> inputs, string? output, string? root, HtmlToPdfOptions options, bool verbose, bool quiet, CliIo io)
    {
        try
        {
            if (inputs.Count > 1)
            {
                return ConvertMany(inputs, output, options, verbose, quiet, io);
            }

            string input = inputs[0];
            HtmlSource source;
            if (input == "-")
            {
                source = HtmlSource.FromBytes(ReadAll(io.Stdin), root);
            }
            else if (input.Contains("://", StringComparison.Ordinal))
            {
                source = HtmlSource.FromUrl(input);
            }
            else
            {
                source = HtmlSource.FromFile(input, root);
            }

            var converter = new HtmlToPdfConverter(options);
            HtmlToPdfResult result;
            string target;
            if (output == "-")
            {
                result = converter.Convert(source, io.Stdout, io.Cancellation);
                target = "standard output";
            }
            else
            {
                target = output ?? DefaultOutput(input);
                result = converter.Convert(source, target, io.Cancellation);
            }

            Report(result, target, verbose, quiet, io);
            return 0;
        }
        catch (OperationCanceledException)
        {
            io.Err.WriteLine("onepdf-html: cancelled.");
            return 130;
        }
        catch (Exception ex) when (ex is HtmlToPdfException or IOException or UnauthorizedAccessException)
        {
            io.Err.WriteLine("onepdf-html: " + ex.Message);
            return 1;
        }
    }

    private static int ConvertMany(List<string> inputs, string? output, HtmlToPdfOptions options, bool verbose, bool quiet, CliIo io)
    {
        if (output is null or "-" || inputs.Any(static i => i == "-" || i.Contains("://", StringComparison.Ordinal)))
        {
            throw new ArgumentException("Several inputs must be files, and need -o <directory>.");
        }

        IReadOnlyList<HtmlToPdfBatchItem> items = HtmlToPdf.ConvertFiles(inputs, output, options, io.Cancellation);
        int failed = 0;
        foreach (HtmlToPdfBatchItem item in items)
        {
            if (item.Succeeded)
            {
                Report(item.Result!, item.OutputPath!, verbose, quiet, io);
            }
            else
            {
                failed++;
                io.Err.WriteLine($"onepdf-html: {item.InputPath}: {item.Error!.Message}");
            }
        }

        return failed == 0 ? 0 : 1;
    }

    private static void Report(HtmlToPdfResult result, string target, bool verbose, bool quiet, CliIo io)
    {
        if (verbose)
        {
            foreach (HtmlToPdfDiagnostic d in result.Diagnostics)
            {
                io.Err.WriteLine(d.ToString());
            }
        }

        if (!quiet)
        {
            int problems = result.Diagnostics.Count(static d => d.Severity != HtmlToPdfSeverity.Info);
            io.Err.WriteLine($"onepdf-html: wrote {result.PageCount} page(s) to {target}" + (problems > 0 ? $"; {problems} diagnostic(s), -v lists them" : string.Empty));
        }
    }

    private static byte[] ReadAll(Stream s)
    {
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static string DefaultOutput(string input)
    {
        if (input == "-")
        {
            throw new ArgumentException("Reading standard input needs -o <output.pdf> (or -o - for standard output).");
        }

        if (input.Contains("://", StringComparison.Ordinal))
        {
            string host = new Uri(input).Host;
            return (host.Length == 0 ? "page" : host) + ".pdf";
        }

        return Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input)) ?? ".", Path.GetFileNameWithoutExtension(input) + ".pdf");
    }

    private static HtmlPageSize ParseSize(string text)
    {
        switch (text.ToUpperInvariant())
        {
            case "A3":
                return HtmlPageSize.A3;
            case "A4":
                return HtmlPageSize.A4;
            case "A5":
                return HtmlPageSize.A5;
            case "B5":
                return HtmlPageSize.B5;
            case "LETTER":
                return HtmlPageSize.Letter;
            case "LEGAL":
                return HtmlPageSize.Legal;
            case "TABLOID":
                return HtmlPageSize.Tabloid;
        }

        string[] parts = text.Split('x', 'X');
        if (parts.Length != 2)
        {
            throw new ArgumentException($"The page size '{text}' is not a name (A4, Letter, ...) or <width>x<height> with an optional unit.");
        }

        // A unit after the second number applies to both: 210x297mm.
        string unit = new(parts[1].Where(static c => char.IsLetter(c)).ToArray());
        string first = parts[0].Any(static c => char.IsLetter(c)) ? parts[0] : parts[0] + unit;
        return new HtmlPageSize(ParseLength(first), ParseLength(parts[1]));
    }

    internal static double ParseLength(string text)
    {
        string t = text.Trim();
        int split = t.Length;
        while (split > 0 && char.IsLetter(t[split - 1]))
        {
            split--;
        }

        double v = double.Parse(t[..split], CultureInfo.InvariantCulture);
        return t[split..].ToLowerInvariant() switch
        {
            "" or "px" => v,
            "mm" => v * 96 / 25.4,
            "cm" => v * 96 / 2.54,
            "in" => v * 96,
            "pt" => v * 96 / 72,
            var u => throw new ArgumentException($"Unknown unit '{u}' in '{text}'; use mm, cm, in, pt or px."),
        };
    }
}
