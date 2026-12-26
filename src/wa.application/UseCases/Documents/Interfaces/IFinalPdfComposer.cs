namespace wa.application.UseCases.Documents;

/// <summary>US-033-01: merges signature images and date stamps into the source PDF. Implemented in wa.infrastructure.</summary>
public interface IFinalPdfComposer
{
    /// <summary>Writes the final PDF.</summary>
    /// <param name="source">The source PDF.</param>
    /// <param name="signatures">The signatures to merge.</param>
    /// <param name="output">Receives the final PDF.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <exception cref="FinalPdfComposeException">The source or a signature image cannot be read.</exception>
    /// <returns>A task that completes when the output is written.</returns>
    Task ComposeAsync(Stream source, IReadOnlyList<FinalSignatureInput> signatures, Stream output, CancellationToken ct);
}

/// <summary>One signature image to merge.</summary>
/// <param name="SignerIndex">Zero-based index over all signers.</param>
/// <param name="PageNumber">One-based target page.</param>
/// <param name="Image">The image bytes (PNG or JPEG).</param>
/// <param name="SignedAtUtc">The sign instant for the date stamp.</param>
public sealed record FinalSignatureInput(int SignerIndex, int PageNumber, byte[] Image, DateTime SignedAtUtc);

/// <summary>Composing failed for a known reason (see <see cref="wa.domain.DocumentFinalFailure"/>).</summary>
public sealed class FinalPdfComposeException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="FinalPdfComposeException"/> class.</summary>
    /// <param name="reason">One of the <see cref="wa.domain.DocumentFinalFailure"/> values.</param>
    public FinalPdfComposeException(string reason)
        : base(reason) => Reason = reason;

    /// <summary>Initializes a new instance of the <see cref="FinalPdfComposeException"/> class.</summary>
    /// <param name="reason">One of the <see cref="wa.domain.DocumentFinalFailure"/> values.</param>
    /// <param name="inner">The underlying error.</param>
    public FinalPdfComposeException(string reason, Exception inner)
        : base(reason, inner) => Reason = reason;

    /// <summary>The closed failure reason.</summary>
    public string Reason { get; }
}
