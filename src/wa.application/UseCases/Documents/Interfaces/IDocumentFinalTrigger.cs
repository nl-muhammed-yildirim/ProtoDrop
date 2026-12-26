namespace wa.application.UseCases.Documents;

/// <summary>US-033-01: starts final-PDF generation in the zip function app (fire-and-forget).</summary>
public interface IDocumentFinalTrigger
{
    /// <summary>Posts the signed trigger request; never throws, never blocks the caller.</summary>
    /// <param name="documentId">The completed document.</param>
    void Fire(Guid documentId);
}
