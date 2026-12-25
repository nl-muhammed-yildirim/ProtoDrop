namespace wa.application.UseCases.Documents;

/// <summary>US-031-01 (EC-031-3): the signature image is larger than <see cref="wa.domain.Signature.MaxImageBytes"/>. The endpoint maps it to 422 SIGNATURE_TOO_LARGE.</summary>
public sealed class SignatureTooLargeException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="SignatureTooLargeException"/> class.</summary>
    public SignatureTooLargeException() : base("The image is too large.") { }
}
