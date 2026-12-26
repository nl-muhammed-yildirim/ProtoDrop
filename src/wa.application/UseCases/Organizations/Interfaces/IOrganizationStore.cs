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
}
