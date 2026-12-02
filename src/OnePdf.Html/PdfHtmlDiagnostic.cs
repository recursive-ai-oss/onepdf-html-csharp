namespace OnePdf.Html;

/// <summary>Where a <see cref="PdfHtmlDiagnostic"/> comes from.</summary>
public enum PdfHtmlDiagnosticSource
{
    /// <summary>A repair or irregularity OnePDF reported while reading the file.</summary>
    Pdf = 0,

    /// <summary>A decision of the converter: something dropped, replaced or reduced.</summary>
    Converter = 1,
}

/// <summary>Something the converter repaired, dropped or reduced, or that OnePDF reported about the file.</summary>
/// <param name="Severity">How serious it is.</param>
/// <param name="Source">Whether OnePDF or the converter reported it.</param>
/// <param name="PageIndex">The zero-based page it concerns, or -1 for the document.</param>
/// <param name="Code">A short stable identifier such as <c>link-dropped</c>; empty for OnePDF diagnostics.</param>
/// <param name="Message">A plain-language description.</param>
public sealed record PdfHtmlDiagnostic(PdfSeverity Severity, PdfHtmlDiagnosticSource Source, int PageIndex, string Code, string Message)
{
    /// <inheritdoc/>
    public override string ToString() =>
        $"{Severity}: {Message}" + (Code.Length > 0 ? $" [{Code}]" : "") + (PageIndex >= 0 ? $" (page {PageIndex + 1})" : "");
}
