using System;
using System.IO;
using OnePdf.Html.Ocr;

namespace OnePdf.Html.Ocr.AotSmoke;

/// <summary>Converts a committed scan (a picture of a page with no text) in both modes under NativeAOT and checks that its text was recognised.</summary>
internal static class Program
{
    private static int Main()
    {
        string pdf = Path.Combine(AppContext.BaseDirectory, "scan.pdf");
        using var source = new OcrTextSource();

        string semantic = PdfHtml.Convert(pdf, new PdfHtmlOptions { TextSource = source });
        Require(semantic.Contains("Spade", StringComparison.Ordinal), "recognised text, semantic");
        Require(semantic.Contains("Steps", StringComparison.Ordinal), "recognised heading, semantic");

        string fixedLayout = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, TextSource = source });
        Require(fixedLayout.Contains(">Spade</span>", StringComparison.Ordinal), "recognised text, fixed layout");
        Require(!fixedLayout.Contains("<script", StringComparison.Ordinal), "no script");

        Console.WriteLine($"ok: semantic {semantic.Length} chars, fixed-layout {fixedLayout.Length} chars");
        return 0;
    }

    private static void Require(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException("AOT smoke failed: " + what);
        }
    }
}
