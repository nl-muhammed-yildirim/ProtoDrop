namespace wa.application.UseCases.Documents;

/// <summary>One page of the sender's document list (T-030-01-02).</summary>
/// <param name="Items">The rows of this page, newest first.</param>
/// <param name="NextCursor">Cursor of the next page; null on the last page.</param>
public sealed record ListMyDocumentsResult(IReadOnlyList<MyDocumentRow> Items, string? NextCursor);
