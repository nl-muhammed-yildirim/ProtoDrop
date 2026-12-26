namespace wa.application.Ports;

/// <summary>US-033-01 (TA-3.6): 30-minute attachment read SAS on a document's final PDF (documents container, permissions r).</summary>
public interface IDocumentFinalSasMinter
{
    /// <summary>Mints a 30-minute read URL (Content-Disposition attachment, signed.pdf) for the final PDF.</summary>
    /// <param name="documentId">The completed document.</param>
    /// <returns>An absolute read-only SAS URL for the final PDF blob.</returns>
    Uri MintDocumentFinal(Guid documentId);
}
