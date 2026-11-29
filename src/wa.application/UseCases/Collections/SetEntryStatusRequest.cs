namespace wa.application.UseCases.Collections;

/// <summary>HTTP body of <c>PATCH /api/v1/collections/{id}/entries/{entryId}</c> (TA-4.2 #31).</summary>
/// <param name="Status">The requested status wire name: <c>accepted</c>, <c>declined</c> or <c>done</c>.</param>
public sealed record SetEntryStatusRequest(string? Status);
