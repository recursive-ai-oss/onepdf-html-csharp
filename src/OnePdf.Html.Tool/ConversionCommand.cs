namespace OnePdf.Html.Tool;

/// <summary>
/// One direction of the tool. The tool picks a command from the first argument (<c>to-html</c>, <c>to-pdf</c>) or from the input: a PDF is converted to
/// HTML, HTML (a file, a URL or standard input) to PDF. A command parses its own arguments.
/// </summary>
internal interface IConversionCommand
{
    /// <summary>The subcommand name.</summary>
    string Name { get; }

    /// <summary>True when this command handles input <paramref name="input"/> (a path, URL or <c>-</c>) whose first bytes are <paramref name="head"/>.</summary>
    bool Accepts(string input, ReadOnlySpan<byte> head);

    /// <summary>Runs the command; returns the process exit code.</summary>
    int Run(string[] args, CliIo io);

    /// <summary>The command's part of the help text.</summary>
    string Usage { get; }
}

/// <summary>The streams a command works with; a test can supply its own.</summary>
internal sealed record CliIo(Stream Stdin, Stream Stdout, TextWriter Out, TextWriter Err, CancellationToken Cancellation);
