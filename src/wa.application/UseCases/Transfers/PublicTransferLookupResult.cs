using wa.domain;

namespace wa.application.UseCases.Transfers;

/// <summary>Outcome of resolving a public link id.</summary>
/// <param name="State">Public state of the link.</param>
/// <param name="Transfer">The transfer; null exactly when the state is <see cref="PublicTransferState.NotFound"/>.</param>
/// <param name="Files">The transfer's files in display order; empty when not found.</param>
public sealed record PublicTransferLookupResult(PublicTransferState State, Transfer? Transfer, IReadOnlyList<PublicFileItem> Files);
