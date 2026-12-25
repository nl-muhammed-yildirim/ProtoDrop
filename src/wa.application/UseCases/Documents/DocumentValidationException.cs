using wa.domain;

namespace wa.application.UseCases.Documents;

/// <summary>A document field failed validation; the endpoint maps it to 400 VALIDATION with <see cref="Field"/> as the error field.</summary>
public sealed class DocumentValidationException : Exception
{
    private DocumentValidationException(string field, string message) : base(message) => Field = field;

    /// <summary>The request field that failed: <c>file</c>, <c>title</c> or <c>signers</c>.</summary>
    public string Field { get; }

    /// <summary>The title is empty after normalization.</summary>
    /// <returns>A new exception for the <c>title</c> field.</returns>
    public static DocumentValidationException ForTitleRequired() => new("title", "Title is required.");

    /// <summary>The title is longer than <see cref="Document.TitleMaxLength"/>.</summary>
    /// <returns>A new exception for the <c>title</c> field.</returns>
    public static DocumentValidationException ForTitleTooLong() => new("title", $"Title must be at most {Document.TitleMaxLength} characters.");

    /// <summary>The selection is not exactly one file.</summary>
    /// <returns>A new exception for the <c>file</c> field.</returns>
    public static DocumentValidationException ForFileCount() => new("file", "Add exactly one PDF file.");

    /// <summary>The file is not a PDF (name or content).</summary>
    /// <returns>A new exception for the <c>file</c> field.</returns>
    public static DocumentValidationException ForNotPdf() => new("file", "Only PDF files can be sent for signature.");

    /// <summary>The signer list is empty after normalization.</summary>
    /// <returns>A new exception for the <c>signers</c> field.</returns>
    public static DocumentValidationException ForSignersRequired() => new("signers", "Add at least one signer.");

    /// <summary>A signer address is not a bare email address.</summary>
    /// <returns>A new exception for the <c>signers</c> field.</returns>
    public static DocumentValidationException ForSignerInvalid() => new("signers", "Enter full email addresses for every signer.");

    /// <summary>The signer list is longer than the plan's MAX_EMAILS.</summary>
    /// <param name="max">The plan limit.</param>
    /// <returns>A new exception for the <c>signers</c> field.</returns>
    public static DocumentValidationException ForTooManySigners(int max) => new("signers", $"You can add at most {max} signers.");

    /// <summary>A named request field failed validation (US-031-01: <c>method</c> or <c>image</c>).</summary>
    /// <param name="field">The request field.</param>
    /// <param name="message">The user-facing message.</param>
    /// <returns>A new exception for <paramref name="field"/>.</returns>
    public static DocumentValidationException ForField(string field, string message) => new(field, message);
}
