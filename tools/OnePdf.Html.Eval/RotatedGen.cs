namespace OnePdf.Html.Eval;

/// <summary>
/// Tables whose text runs sideways on the displayed page, in the two ways a file gets there: the page carries <c>/Rotate</c> 90, 180 or 270 over
/// upright content (a scanned or exported landscape sheet), or the content itself is drawn turned on an upright page (a wide table printed along the
/// long edge of a portrait sheet). A reader turns the page to read it, so the truth is the table as it reads: the same tree as the upright document.
/// </summary>
internal static class RotatedGen
{
    /// <summary>Tables of every look that can be told apart upright: unruled, with a header rule, row spans, striped rows, wrapped cells, full grid.</summary>
    private static readonly string[] Bases = ["t-unruled", "t-rowspans-unruled", "t-headrule", "t-zebra", "t-wrapped-unruled", "t-ruled", "t-multihead-unruled"];

    internal static void Write(string dir)
    {
        Directory.CreateDirectory(dir);
        Dictionary<string, GenDoc> docs = SemanticGen.Documents().ToDictionary(static d => d.Name);
        foreach (string name in Bases)
        {
            GenDoc d = docs[name];
            foreach (int degrees in new[] { 90, 180, 270 })
            {
                GenDoc r = d with { Name = $"h-rot{degrees}-{name[2..]}", Title = d.Title + $", page turned {degrees} degrees" };
                string path = Path.Combine(dir, r.Name + ".pdf");
                string upright = path + ".upright";
                SemanticGen.WritePdf(r, upright);
                using (var doc = PdfDocument.Open(upright, new PdfOpenOptions { AllowEditing = true }))
                {
                    doc.SetPageRotation(0, degrees);
                    doc.Save(path);
                }

                File.Delete(upright);
                SemanticGen.WriteTruth(Path.Combine(dir, r.Name + ".truth.json"), r, SemanticGen.Truth(r));
            }

            foreach (int turn in new[] { 90, 270 })
            {
                GenDoc r = d with { Name = $"h-side{turn}-{name[2..]}", Title = d.Title + $", drawn turned {turn} degrees", Turn = turn };
                SemanticGen.WritePdf(r, Path.Combine(dir, r.Name + ".pdf"));
                SemanticGen.WriteTruth(Path.Combine(dir, r.Name + ".truth.json"), r, SemanticGen.Truth(r));
            }
        }
    }
}
