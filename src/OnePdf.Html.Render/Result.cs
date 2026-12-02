namespace OnePdf.Html.Render;

/// <summary>How serious a <see cref="HtmlToPdfDiagnostic"/> is.</summary>
public enum HtmlToPdfSeverity
{
    /// <summary>Information: nothing was lost.</summary>
    Info = 0,

    /// <summary>Something was left out or approximated: a resource was refused or missing, a feature drew as an image.</summary>
    Warning = 1,
}

/// <summary>Something the conversion refused, skipped or approximated.</summary>
/// <param name="Severity">How serious it is.</param>
/// <param name="Code">A short stable identifier such as <c>resource-refused</c>.</param>
/// <param name="Message">A plain-language description.</param>
public sealed record HtmlToPdfDiagnostic(HtmlToPdfSeverity Severity, string Code, string Message)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Severity}: {Message} [{Code}]";
}

/// <summary>What a conversion did.</summary>
public sealed class HtmlToPdfResult
{
    internal HtmlToPdfResult(int pageCount, IReadOnlyList<HtmlToPdfDiagnostic> diagnostics, string? title, byte[]? bytes)
    {
        PageCount = pageCount;
        Diagnostics = diagnostics;
        Title = title;
        Bytes = bytes;
    }

    /// <summary>The number of pages written.</summary>
    public int PageCount { get; }

    /// <summary>What was refused, skipped or approximated: resources outside the allowed folder or over a limit, network refusals, missing files, and what the renderer drew as an image.</summary>
    public IReadOnlyList<HtmlToPdfDiagnostic> Diagnostics { get; }

    /// <summary>The title written to the PDF, or null when there is none.</summary>
    public string? Title { get; }

    /// <summary>The PDF itself for the methods that return bytes; null when the conversion wrote to a stream or file.</summary>
    public byte[]? Bytes { get; }
}

/// <summary>Why a conversion failed.</summary>
public enum HtmlToPdfFailure
{
    /// <summary>The input could not be read or is over <see cref="HtmlResourceLimits.MaxInputBytes"/>.</summary>
    Input = 0,

    /// <summary>The page, a style sheet or another required fetch over the network failed (the input URL itself; other resources are skipped with a diagnostic).</summary>
    Network = 1,

    /// <summary>The document is too large or too deep for a limit: pages, nodes or output size.</summary>
    Limit = 2,

    /// <summary>The file would break a rule of the requested profile (PDF/UA-1 or PDF/A-2a), for example a missing title or language. The message lists the rules.</summary>
    ProfileViolation = 3,

    /// <summary>The renderer could not write the file for another reason.</summary>
    Render = 4,
}

/// <summary>A conversion could not produce a PDF. Argument mistakes throw <see cref="ArgumentException"/>; cancellation throws <see cref="OperationCanceledException"/>.</summary>
public sealed class HtmlToPdfException : Exception
{
    /// <summary>Creates the exception.</summary>
    public HtmlToPdfException(HtmlToPdfFailure failure, string message)
        : base(message)
    {
        Failure = failure;
    }

    /// <summary>Creates the exception with the exception that caused it.</summary>
    public HtmlToPdfException(HtmlToPdfFailure failure, string message, Exception? innerException)
        : base(message, innerException)
    {
        Failure = failure;
    }

    /// <summary>Creates the exception with a generic message.</summary>
    public HtmlToPdfException()
        : base("The HTML could not be converted to PDF.")
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public HtmlToPdfException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and a cause.</summary>
    public HtmlToPdfException(string message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Why it failed.</summary>
    public HtmlToPdfFailure Failure { get; }
}
