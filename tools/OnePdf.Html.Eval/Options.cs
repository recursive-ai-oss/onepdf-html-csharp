namespace OnePdf.Html.Eval;

/// <summary>Command-line options shared by the commands.</summary>
internal sealed class Options
{
    internal string Command { get; set; } = "";

    internal string Set { get; set; } = "";

    internal string? FilesDir { get; set; }

    internal string Results { get; set; } = "eval-results";

    internal string Work { get; set; } = "eval-work";

    internal string Chrome { get; set; } = FindChrome();

    internal int Dpi { get; set; } = 96;

    internal int Timeout { get; set; } = 300;

    internal string? Only { get; set; }

    internal int Limit { get; set; }

    internal bool Tagged { get; set; }

    internal string PageSelector { get; set; } = "[data-page-no], .pf, section.page, .page";

    internal List<Converter> Converters { get; } = [];

    internal string? OutDir { get; set; }

    internal string? Html { get; set; }

    internal static string FindChrome()
    {
        string? env = Environment.GetEnvironmentVariable("CHROME");
        if (!string.IsNullOrEmpty(env))
        {
            return env;
        }

        foreach (string c in new[] { "/usr/bin/google-chrome", "/usr/bin/google-chrome-stable", "/usr/bin/chromium", "/usr/bin/chromium-browser" })
        {
            if (File.Exists(c))
            {
                return c;
            }
        }

        return "google-chrome";
    }

    internal static Options? Parse(string[] args, out string error)
    {
        error = "";
        if (args.Length == 0)
        {
            error = "no command";
            return null;
        }

        var o = new Options { Command = args[0] };
        string? oursArgs = null;
        string? oursExe = null;
        for (int i = 1; i < args.Length; i++)
        {
            string a = args[i];
            string? Next() => i + 1 < args.Length ? args[++i] : null;
            switch (a)
            {
                case "--set":
                    o.Set = Next() ?? "";
                    break;
                case "--files":
                    o.FilesDir = Next();
                    break;
                case "--results":
                    o.Results = Next() ?? o.Results;
                    break;
                case "--work":
                    o.Work = Next() ?? o.Work;
                    break;
                case "--chrome":
                    o.Chrome = Next() ?? o.Chrome;
                    break;
                case "--dpi":
                    o.Dpi = int.Parse(Next() ?? "96", CultureInfo.InvariantCulture);
                    break;
                case "--timeout":
                    o.Timeout = int.Parse(Next() ?? "300", CultureInfo.InvariantCulture);
                    break;
                case "--only":
                    o.Only = Next();
                    break;
                case "--limit":
                    o.Limit = int.Parse(Next() ?? "0", CultureInfo.InvariantCulture);
                    break;
                case "--tagged":
                    o.Tagged = true;
                    break;
                case "--page-selector":
                    o.PageSelector = Next() ?? o.PageSelector;
                    break;
                case "--converter":
                    oursExe = Next();
                    break;
                case "--converter-args":
                    oursArgs = Next();
                    break;
                case "--pdf2htmlex":
                    o.Converters.Add(new Converter("pdf2htmlEX", Next(), "--dest-dir {out} {in}", null, null));
                    break;
                case "--dropin":
                    string spec = Next() ?? "";
                    int eq = spec.IndexOf('=', StringComparison.Ordinal);
                    if (eq <= 0)
                    {
                        error = "--dropin needs name=folder";
                        return null;
                    }

                    o.Converters.Add(new Converter(spec[..eq], null, "", Path.GetFullPath(spec[(eq + 1)..])));
                    break;
                case "--competitor":
                    string c = Next() ?? "";
                    int ceq = c.IndexOf('=', StringComparison.Ordinal);
                    int bar = c.IndexOf('|', StringComparison.Ordinal);
                    if (ceq <= 0 || bar < ceq)
                    {
                        error = "--competitor needs name=exe|args with {in} {out} {outfile} {mode}";
                        return null;
                    }

                    o.Converters.Add(new Converter(c[..ceq], c[(ceq + 1)..bar], c[(bar + 1)..], null));
                    break;
                case "--out":
                    o.OutDir = Next();
                    break;
                case "--html":
                    o.Html = Next();
                    break;
                default:
                    error = "unknown option " + a;
                    return null;
            }
        }

        if (oursExe is not null)
        {
            o.Converters.Insert(0, new Converter("onepdf-html", oursExe, oursArgs ?? Converter.OursArgs, null));
        }

        o.Work = Path.GetFullPath(o.Work);
        o.Results = Path.GetFullPath(o.Results);
        return o;
    }
}
