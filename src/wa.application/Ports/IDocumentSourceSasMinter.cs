namespace wa.application.Ports;

/// <summary>T-031-01-02 (TA-3.6): 30-minute inline read SAS on a document's source PDF (documents container, permissions r).</summary>
public interface IDocumentSourceSasMinter
{
    /// <summary>Mints a 30-minute inline read URL for the source PDF.</summary>
    /// <param name="documentId">The document whose source PDF the active signer views.</param>
    /// <returns>An absolute read-only SAS URL for the source PDF blob.</returns>
    Uri MintDocumentSource(Guid documentId);
}
