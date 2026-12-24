namespace wa.application.UseCases.Documents;

/// <summary>US-030-01 (AC-030-5, D-40): the viewer's plan does not include document signing.
/// The endpoint maps it to 403 FORBIDDEN, keeping the closed code list intact.</summary>
public sealed class DocumentForbiddenException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="DocumentForbiddenException"/> class.</summary>
    public DocumentForbiddenException() : base("Sign requires Pro.") { }
}
