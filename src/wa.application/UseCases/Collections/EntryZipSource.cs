using wa.application.UseCases.Transfers;

namespace wa.application.UseCases.Collections;

/// <summary>US-027-02: what the API handler and the f-zip entry trigger need to build one entry's zip.</summary>
/// <param name="OwnerAppUserId">Id of the user who owns the collection the entry belongs to.</param>
/// <param name="OwnerPlanCode">Code of the owner's plan, or null when the owner row has no plan (resolves to the guest plan).</param>
/// <param name="Files">The entry's files in <c>SortOrder</c> order.</param>
public sealed record EntryZipSource(Guid OwnerAppUserId, string? OwnerPlanCode, IReadOnlyList<PublicFileItem> Files);
