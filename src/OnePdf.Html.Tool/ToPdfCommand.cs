namespace OnePdf.Html.Tool;
/// <summary>
/// The HTML to PDF direction. This build does not include it: the command exists so the tool's shape is final, and answers with a clear message.
/// The unit that adds HTML to PDF replaces this class with the real command and registers nothing else.
/// </summary>
internal sealed class ToPdfCommand : IConversionCommand
{
    public string Name => "to-pdf";

    public string Usage => "  onepdf-html to-pdf <input.html|URL|-> [-o <output.pdf>]\n      Converts HTML to PDF. Not available in this build.";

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
        io.Err.WriteLine("onepdf-html: converting HTML to PDF is not available in this build.");
        return 2;
    }
}
