namespace OnePdf.Html.Tool;

/// <summary>Command-line entry: picks the direction and runs its command.</summary>
internal static class Cli
{
    private static readonly IConversionCommand[] Commands = [new ToHtmlCommand(), new ToPdfCommand()];

    internal static int Run(string[] args, Stream stdin, Stream stdout, TextWriter @out, TextWriter err, CancellationToken cancellation)
    {
        var io = new CliIo(stdin, stdout, @out, err, cancellation);
        if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
        {
            Help(io);
            return args.Length == 0 ? 2 : 0;
        }

        if (args.Contains("--version"))
        {
            io.Out.WriteLine(typeof(Cli).Assembly.GetName().Version?.ToString(3) ?? "0");
            return 0;
        }

        // An explicit subcommand wins.
        foreach (IConversionCommand c in Commands)
        {
            if (args[0] == c.Name)
            {
                return c.Run(args[1..], io);
            }
        }

        string? input = args.FirstOrDefault(static a => a == "-" || a.Length == 0 || a[0] != '-');
        if (input is null)
        {
            io.Err.WriteLine("onepdf-html: no input. Try --help.");
            return 2;
        }

        byte[] head = [];
        if (input != "-" && !input.Contains("://", StringComparison.Ordinal) && File.Exists(input))
        {
            using var fs = new FileStream(input, FileMode.Open, FileAccess.Read, FileShare.Read);
            head = new byte[8];
            int n = fs.Read(head, 0, head.Length);
            head = head[..n];
        }
        else if (input == "-")
        {
            // Standard input is read once; sniff it, then give the command the bytes.
            using var ms = new MemoryStream();
            stdin.CopyTo(ms);
            io = io with { Stdin = new MemoryStream(ms.ToArray()) };
            byte[] all = ((MemoryStream)io.Stdin).ToArray();
            head = all.Length > 8 ? all[..8] : all;
        }

        foreach (IConversionCommand c in Commands)
        {
            if (c.Accepts(input, head))
            {
                return c.Run(args, io);
            }
        }

        io.Err.WriteLine($"onepdf-html: cannot tell which conversion '{input}' needs; use onepdf-html to-html or to-pdf.");
        return 2;
    }

    private static void Help(CliIo io)
    {
        io.Out.WriteLine("onepdf-html: convert between PDF and HTML.");
        io.Out.WriteLine();
        foreach (IConversionCommand c in Commands)
        {
            io.Out.WriteLine(c.Usage);
            io.Out.WriteLine();
        }

        io.Out.WriteLine("The direction follows the input: .pdf files become HTML; .html, .htm, URLs and standard input become PDF.");
        io.Out.WriteLine("Exit codes: 0 done, 1 failed, 2 usage, 3 password needed, 130 cancelled.");
    }
}
