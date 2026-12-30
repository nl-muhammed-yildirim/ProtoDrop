namespace wa.application.UseCases.Organizations;

/// <summary>Persistence port for organizations (US-040-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface IOrganizationStore
{
    /// <summary>
    /// Writes the organization, its General workspace, the creator's membership, the audit row and <c>AppUser.PrimaryOrgId</c> (first-org-wins) in one transaction.
    /// The user row is locked first, so two creates by one user serialise.
    /// </summary>
    /// <param name="draft">What to write.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The outcome; only <see cref="OrgCreateOutcome.Created"/> wrote anything.</returns>
    Task<OrgCreateOutcome> CreateAsync(OrganizationDraft draft, CancellationToken ct);

    /// <summary>Finds which of the slugs are already used.</summary>
    /// <param name="slugs">Slugs to check.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The subset that is taken.</returns>
    Task<IReadOnlySet<string>> TakenSlugsAsync(IReadOnlyCollection<string> slugs, CancellationToken ct);

    /// <summary>Lists the organizations where the user is an active member (<c>LeftAtUtc</c> null), the user's primary organization first, then by name (TA-4.2 #51).</summary>
    /// <param name="userId">The caller.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>One row per active membership; empty when none.</returns>
    Task<IReadOnlyList<MyOrgSummary>> ListForMemberAsync(Guid userId, CancellationToken ct);

    /// <summary>Renames the organization in one transaction (TA-4.2 #58): the Organization row is locked, the name is written and the org.updated audit row is inserted only when the name changed.</summary>
    /// <param name="rename">What to write.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The organization as stored after the call with the actor's role; null when the organization or the actor's active membership is missing.</returns>
    Task<MyOrgSummary?> RenameAsync(OrganizationRename rename, CancellationToken ct);
}
