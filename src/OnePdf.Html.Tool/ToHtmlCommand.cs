using System.Globalization;
using OnePdf.Html.Ocr;

namespace OnePdf.Html.Tool;

/// <summary>PDF to HTML.</summary>
internal sealed class ToHtmlCommand : IConversionCommand
{
    public string Name => "to-html";

    public string Usage =>
        "  onepdf-html [to-html] <input.pdf|-> [-o <output>] [options]\n" +
        "      Converts a PDF to HTML. Without -o the output is <input>.html beside the input\n" +
        "      (with --per-page, the directory <input>_pages). '-o -' writes one document to standard output.\n" +
        "      -m, --mode semantic|fixed   reflowing text (default) or fixed-layout pages\n" +
        "          --pages 1-3,7,10-       pages to convert, one-based (default: all)\n" +
        "          --password <text>       password of an encrypted PDF\n" +
        "          --per-page              one HTML file per page in a directory, plus index.html\n" +
        "          --assets inline|files   images inside the HTML (default) or as files beside it\n" +
        "          --dpi <n>               resolution of the fixed-layout page picture (default 144)\n" +
        "          --zoom <x>              scale of fixed-layout pages (default 1)\n" +
        "          --lazy                  draw fixed-layout pages only when they scroll into view\n" +
        "          --fonts web|css         fixed layout: web fonts built from the PDF's glyphs (default) or CSS font families by name\n" +
        "          --ocr auto|always|never recognise text from the page picture: only where a page has no usable text (default),\n" +
        "                                  on every page, or never\n" +
        "          --ocr-lang <tags>       the document's languages, e.g. en,de (the recogniser reads Latin, Greek and Cyrillic)\n" +
        "      -j, --parallel <n>          pages converted at once (default: up to 4)\n" +
        "      -v, --verbose               list every diagnostic; -q, --quiet: no summary";

    public bool Accepts(string input, ReadOnlySpan<byte> head) =>
        head.StartsWith("%PDF"u8) || input.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);

    public int Run(string[] args, CliIo io)
    {
        string? input = null;
        string? output = null;
        var mode = PdfHtmlMode.Semantic;
        PdfHtmlPageRanges ranges = PdfHtmlPageRanges.All;
        string? password = null;
        bool perPage = false;
        var assets = PdfHtmlAssetMode.Inline;
        double dpi = 144;
        double zoom = 1;
        bool lazy = false;
        var fonts = PdfHtmlFontMode.WebFonts;
        int parallel = 0;
        bool verbose = false;
        bool quiet = false;
        OcrMode ocr = OcrMode.Auto;
        string[] ocrLanguages = [];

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
                    case "-m":
                    case "--mode":
                        string m = Value();
                        mode = m switch
                        {
                            "semantic" => PdfHtmlMode.Semantic,
                            "fixed" or "fixed-layout" => PdfHtmlMode.FixedLayout,
                            _ => throw new ArgumentException($"The mode must be 'semantic' or 'fixed', not '{m}'."),
                        };
                        break;
                    case "--pages":
                        ranges = PdfHtmlPageRanges.Parse(Value());
                        break;
                    case "--password":
                        password = Value();
                        break;
                    case "--per-page":
                        perPage = true;
                        break;
                    case "--assets":
                        string s = Value();
                        assets = s switch
                        {
                            "inline" => PdfHtmlAssetMode.Inline,
                            "files" => PdfHtmlAssetMode.Files,
                            _ => throw new ArgumentException($"--assets must be 'inline' or 'files', not '{s}'."),
                        };
                        break;
                    case "--dpi":
                        dpi = double.Parse(Value(), CultureInfo.InvariantCulture);
                        break;
                    case "--zoom":
                        zoom = double.Parse(Value(), CultureInfo.InvariantCulture);
                        break;
                    case "--lazy":
                        lazy = true;
                        break;
                    case "--fonts":
                        string fv = Value();
                        fonts = fv switch
                        {
                            "web" => PdfHtmlFontMode.WebFonts,
                            "css" => PdfHtmlFontMode.CssFamilies,
                            _ => throw new ArgumentException($"--fonts must be 'web' or 'css', not '{fv}'."),
                        };
                        break;
                    case "--ocr":
                        string o = Value();
                        ocr = o switch
                        {
                            "auto" => OcrMode.Auto,
                            "always" => OcrMode.Always,
                            "never" => OcrMode.Never,
                            _ => throw new ArgumentException($"--ocr must be 'auto', 'always' or 'never', not '{o}'."),
                        };
                        break;
                    case "--ocr-lang":
                        ocrLanguages = Value().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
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

                        input = input is null ? a : throw new ArgumentException("Only one input file is accepted.");
                        break;
                }
            }

            if (input is null)
            {
                throw new ArgumentException("No input file.");
            }

            using OcrTextSource? source = ocr == OcrMode.Never ? null : new OcrTextSource(new OcrTextSourceOptions { Mode = ocr, Languages = ocrLanguages });
            var options = new PdfHtmlOptions
            {
                TextSource = source,
                Mode = mode,
                PageRanges = ranges,
                Password = password,
                Layout = perPage ? PdfHtmlOutputLayout.PagePerFile : PdfHtmlOutputLayout.SingleFile,
                Assets = assets,
                RasterDpi = dpi,
                Zoom = zoom,
                LazyPages = lazy,
                Fonts = fonts,
                MaxDegreeOfParallelism = parallel,
            };
            return Convert(input, output, options, verbose, quiet, io);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            io.Err.WriteLine("onepdf-html: " + ex.Message);
            return 2;
        }
    }

    private static int Convert(string input, string? output, PdfHtmlOptions options, bool verbose, bool quiet, CliIo io)
    {
        try
        {
            using PdfHtmlConverter converter = input == "-"
                ? PdfHtmlConverter.Open(io.Stdin, options)
                : PdfHtmlConverter.Open(input, options);
            PdfHtmlResultInfo info;
            if (output == "-")
            {
                using var sink = new PdfHtmlStreamSink(io.Stdout);
                converter.ConvertTo(sink, io.Cancellation);
                info = new PdfHtmlResultInfo("standard output");
            }
            else
            {
                string target = output ?? DefaultOutput(input, options);
                using var sink = new PdfHtmlFileSink(target, options.Layout, options.Assets);
                try
                {
                    converter.ConvertTo(sink, io.Cancellation);
                }
                catch
                {
                    sink.Abort();
                    throw;
                }

                info = new PdfHtmlResultInfo(target);
            }

            IReadOnlyList<PdfHtmlDiagnostic> diagnostics = converter.Diagnostics;
            if (verbose)
            {
                foreach (PdfHtmlDiagnostic d in diagnostics)
                {
                    io.Err.WriteLine(d.ToString());
                }
            }

            if (!quiet)
            {
                int problems = diagnostics.Count(static d => d.Severity != PdfSeverity.Info);
                io.Err.WriteLine($"onepdf-html: wrote {converter.SelectedPages.Count} page(s) to {info.Target}" + (problems > 0 ? $"; {problems} diagnostic(s), -v lists them" : string.Empty));
            }

            return 0;
        }
        catch (PdfPasswordException ex)
        {
            io.Err.WriteLine("onepdf-html: the PDF is encrypted and the password is missing or wrong (--password). " + ex.Message);
            return 3;
        }
        catch (OperationCanceledException)
        {
            io.Err.WriteLine("onepdf-html: cancelled.");
            return 130;
        }
        catch (Exception ex) when (ex is PdfException or PdfHtmlLimitException or IOException or UnauthorizedAccessException)
        {
            io.Err.WriteLine("onepdf-html: " + ex.Message);
            return 1;
        }
    }

    private static string DefaultOutput(string input, PdfHtmlOptions options)
    {
        if (input == "-")
        {
            throw new ArgumentException("Reading standard input needs -o <output> (or -o - for standard output).");
        }

        string stem = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(input)) ?? ".", Path.GetFileNameWithoutExtension(input));
        return options.Layout == PdfHtmlOutputLayout.PagePerFile ? stem + "_pages" : stem + ".html";
    }

    private readonly record struct PdfHtmlResultInfo(string Target);
}
