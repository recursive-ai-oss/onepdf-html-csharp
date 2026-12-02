namespace OnePdf.Html;

/// <summary>Raised when the output of a conversion would pass one of the bounds in <see cref="PdfHtmlOptions"/> and cannot be reduced.</summary>
public sealed class PdfHtmlLimitException : Exception
{
    /// <summary>Creates the exception with a message.</summary>
    public PdfHtmlLimitException(string message) : base(message) { }

    /// <summary>Creates the exception with a message and the exception that caused it.</summary>
    public PdfHtmlLimitException(string message, Exception? innerException) : base(message, innerException) { }

    /// <summary>Creates the exception with no message.</summary>
    public PdfHtmlLimitException() : base("A conversion limit was exceeded.") { }
}
