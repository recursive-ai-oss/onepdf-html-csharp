using System;
using Aspose.Pdf;

// Converts one PDF to one HTML file, with everything embedded, through Aspose.PDF's documented HtmlSaveOptions.
if (args.Length < 3 || args[1] != "-o")
{
    Console.Error.WriteLine("usage: aspose-html <in.pdf> -o <out.html> [--mode fixed|semantic]");
    return 2;
}

try
{
    using var document = new Document(args[0]);
    var options = new HtmlSaveOptions { SplitIntoPages = false, PartsEmbeddingMode = HtmlSaveOptions.PartsEmbeddingModes.EmbedAllIntoHtml };
    document.Save(args[2], options);
    return 0;
}
catch (Exception e)
{
    Console.Error.WriteLine("error: " + e.Message + (Environment.GetEnvironmentVariable("ASPOSE_TRACE") == "1" ? "\n" + e : ""));
    return 1;
}
