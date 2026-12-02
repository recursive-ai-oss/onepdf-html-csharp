using System;
using System.IO;

namespace OnePdf.Html.AotSmoke;

/// <summary>Converts the small committed PDF in both modes under NativeAOT and checks what comes out.</summary>
internal static class Program
{
    private static int Main()
    {
        string pdf = Path.Combine(AppContext.BaseDirectory, "smoke.pdf");
        string semantic = PdfHtml.Convert(pdf);
        Require(semantic.Contains("Smoke test page", StringComparison.Ordinal), "semantic text");
        Require(semantic.Contains("&lt;markup&gt; &amp; text", StringComparison.Ordinal), "escaped text");
        Require(semantic.Contains("href=\"https://example.org/\"", StringComparison.Ordinal), "link");
        Require(!semantic.Contains("<script", StringComparison.Ordinal), "no script");

        string fixedLayout = PdfHtml.Convert(pdf, new PdfHtmlOptions { Mode = PdfHtmlMode.FixedLayout, MaxDegreeOfParallelism = 2 });
        // Fixed layout draws the page from its content: vector graphics as SVG, no picture of the whole page.
        Require(fixedLayout.Contains("<svg", StringComparison.Ordinal), "vector content");
        Require(!fixedLayout.Contains("<img class=\"bg\"", StringComparison.Ordinal), "no page picture");
        Require(fixedLayout.Contains("Smoke", StringComparison.Ordinal), "page text");
        Require(!fixedLayout.Contains("<script", StringComparison.Ordinal), "no script in fixed layout");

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
